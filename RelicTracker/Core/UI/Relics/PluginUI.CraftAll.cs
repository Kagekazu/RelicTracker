using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Crafting;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const uint DesynthesisUnlock = 95; // GeneralAction 5
    private const int DesynthesisLevel = 30;
    private const long FetchGraceMs = 40_000;
    private static readonly Lazy<HashSet<uint>> Fish = new(() => [.. Svc.Data.GetExcelSheet<FishParameter>().Select(row => row.Item.RowId).Where(item => item != 0)]);

    private sealed record CraftTarget(uint Item, bool Hq, int Total)
    {
        public int Missing => Math.Max(0, Total - (int)BagCount(Item, Hq));
    }

    private unsafe bool CanDesynthesizeFor(uint part)
    {
        if (!AgedParts.Sources.TryGetValue(part, out var aged) || !UIState.Instance()->IsUnlockLinkUnlocked(DesynthesisUnlock))
        {
            return false;
        }

        var job = (Job)(Svc.Data.GetExcelSheet<Item>().GetRowOrDefault(aged)?.ClassJobRepair.RowId ?? 0);
        return JobLevel(job) >= DesynthesisLevel
               && (GetOnCharacterItemCount(aged) > 0 || (config.AgedPartsGil >= AgedParts.Price && KnightshopperIpc.IsReady && SoldForGil(aged)));
    }

    private StepAction DesynthAction(IReadOnlyList<CraftPlan.Material> parts)
    {
        DesynthPart[] wanted = [.. parts.Select(part => new DesynthPart(AgedParts.Sources[part.ItemId], part.ItemId, part.Total))];
        int Missing(DesynthPart part) => Math.Max(0, part.Wanted - (int)GetOnCharacterItemCount(part.Part));
        bool Done() => wanted.All(part => Missing(part) == 0);
        var spent = 0;
        var rounds = 0;

        (List<StepAction> Actions, List<ManualStep> Manual) Plan()
        {
            rounds++;
            DesynthPart[] open = [.. wanted.Where(part => Missing(part) > 0)];
            if (open.Any(part => GetOnCharacterItemCount(part.Aged) > 0))
            {
                return ([DesynthesizeAction(open)], []);
            }

            var buy = AgedParts.Purchases([.. open.Select(part => (part.Aged, Missing(part)))], config.AgedPartsGil - spent);
            if (buy.Count == 0)
            {
                return ([], [Loc.Format(RelicsStrings.AgedPartsLimit, config.AgedPartsGil, string.Join(", ", open.Select(part => $"{Missing(part):N0} × {ItemDisplayNames.Resolve(part.Part)}")))]);
            }

            (uint ItemId, uint Quantity)[] targets = [.. buy.Select(entry => (entry.Key, GetOnCharacterItemCount(entry.Key) + (uint)entry.Value))];
            return ([KnightshopperAction(
                Loc.Format(RelicsStrings.RunnerBuy, string.Join(", ", buy.Select(entry => $"{entry.Value:N0} × {ItemDisplayNames.Resolve(entry.Key)}")), KnightshopperIpc.CurrencyLabel(KnightshopperCurrency.Gil)),
                KnightshopperCurrency.Gil,
                () => targets,
                () => targets.All(target => GetOnCharacterItemCount(target.ItemId) >= target.Quantity)) with
            {
                Finished = () => spent += buy.Values.Sum() * AgedParts.Price,
            }], []);
        }

        return RunAction(
            Loc.Format(RelicsStrings.RunnerDesynth, string.Join(", ", parts.Select(MaterialText))),
            () =>
            {
                spent = 0;
                return new ProgressLoop(() => Environment.TickCount64, Done, () => rounds, Plan);
            },
            Done,
            LoopOutcome,
            loop => loop.CurrentLabel);
    }

    private static StepAction DesynthesizeAction(DesynthPart[] parts) => RunAction(
        Loc.Format(RelicsStrings.RunnerDesynth, string.Join(", ", parts.Select(part => ItemDisplayNames.Resolve(part.Part)))),
        () => new DesynthRun(new GameDesynthWorld(item => (int)GetOnCharacterItemCount(item)), () => Environment.TickCount64, parts),
        () => !parts.Any(part => GetOnCharacterItemCount(part.Aged) > 0 && GetOnCharacterItemCount(part.Part) < part.Wanted),
        run => run.Failure == DesynthFailure.None ? null : RelicsStrings.DesynthFailed);

    private StepAction CraftAllAction(string label, IReadOnlyList<(uint Item, bool Hq, int Short)> items)
    {
        CraftTarget[] targets = [];
        HashSet<uint> givenUp = [];
        HashSet<uint> provenHq = [];
        (CraftTarget Target, int Missing)? last = null;
        var fetched = false;
        var rounds = 0;

        (List<StepAction> Actions, List<ManualStep> Manual) Plan()
        {
            rounds++;
            if (last is var (crafted, before))
            {
                (crafted.Missing < before ? provenHq : givenUp).Add(crafted.Item);
            }

            last = null;
            var open = targets.Where(target => target.Missing > 0).ToList();
            var job = (Job)Svc.PlayerState.ClassJob.RowId;
            if (!fetched)
            {
                fetched = true;
                if (FetchActions(CraftMaterials(open.Select(target => (target.Item, target.Missing)), job)) is { Count: > 0 } fetch)
                {
                    return ([.. fetch.Select(Tolerant)], []);
                }
            }

            foreach (var target in open.Where(target => !givenUp.Contains(target.Item)))
            {
                // A normal-quality result wastes rare materials, so the first one shows whether the rest can go.
                for (var amount = target.Hq && !provenHq.Contains(target.Item) ? 1 : target.Missing; amount > 0; amount--)
                {
                    var plan = CraftPlan.Make([(target.Item, amount)], job, new(item => (int)GetOnCharacterItemCount(item), KnownRecipes, JobLevel, _ => 0, _ => false, _ => false, _ => false, _ => false));
                    if (plan.Materials.Count == 0)
                    {
                        last = (target, target.Missing);
                        return ([Tolerant(DismountAction()), .. plan.Crafts.Select(step => Tolerant(CraftRecipeAction(step)))], []);
                    }
                }
            }

            var materials = CraftMaterials(open.Select(target => (target.Item, target.Missing)), job);
            var missing = MissingForCraft(materials.Select(material => material with { Source = CraftPlan.ESource.Missing }));
            List<ManualStep> manual = [missing.Count > 0 ? Loc.Format(RelicsStrings.CraftStillNeeds, string.Join(", ", missing)) : RelicsStrings.CraftNeedsHighQuality];
            if (IsAway && materials.Any(material => material.Source == CraftPlan.ESource.Retainers
                || (material.Source == CraftPlan.ESource.Gathering && NodeTimes.NeedsHomeWorld(Svc.Data.Excel, material.ItemId))))
            {
                manual.Add(Loc.Format(RelicsStrings.GatherNeedsHome, WorldName(HomeWorld)));
            }

            return ([], manual);
        }

        return RunAction(
            label,
            () =>
            {
                targets = [.. items.Select(item => new CraftTarget(item.Item, item.Hq, (int)BagCount(item.Item, item.Hq) + item.Short))];
                (fetched, last) = (false, null);
                givenUp.Clear();
                provenHq.Clear();
                return new ProgressLoop(() => Environment.TickCount64, () => targets.All(target => target.Missing == 0), () => rounds, Plan);
            },
            () => targets.Length > 0 && targets.All(target => target.Missing == 0),
            LoopOutcome,
            loop => loop.CurrentLabel is { } now ? loop.CurrentStatus is { } status ? $"{now}: {status}" : now : null);
    }

    private static StepAction DismountAction() => RetryAction(
        RelicsStrings.RunnerDismount,
        () =>
        {
            new GameDesynthWorld(_ => 0).Dismount();
            return true;
        },
        () => !Svc.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Mounted],
        string.Empty) with
    {
        Quiet = true,
    };

    private static StepAction CraftRecipeAction(CraftPlan.Step step)
    {
        int? before = null;
        return new(
            Loc.Format(RelicsStrings.RunnerCraft, $"{step.Runs * step.Yield:N0} × {ItemDisplayNames.Resolve(step.ItemId)}"),
            () =>
            {
                before = (int)GetOnCharacterItemCount(step.ItemId);
                return ArtisanIpc.TryCraft(step.RecipeId, step.Runs, out var error) ? null : error;
            },
            ArtisanIpc.IsCrafting,
            () => before is { } held && GetOnCharacterItemCount(step.ItemId) >= held + (step.Runs * step.Yield) && !ArtisanIpc.IsBusy(),
            ArtisanIpc.StopOurs);
    }

    // One material that can't be had must not keep the others from being fetched and crafted.
    private static StepAction Tolerant(StepAction action)
    {
        var (started, sawBusy, over) = (0L, false, false);
        return action with
        {
            Start = () =>
            {
                (started, sawBusy, over) = (Environment.TickCount64, false, false);
                if (action.Start() is { } error)
                {
                    RunnerLog($"Skipped: {action.Label}: {error}");
                    over = true;
                }

                return null;
            },
            IsBusy = () =>
            {
                if (over)
                {
                    return false;
                }

                if (action.IsBusy())
                {
                    sawBusy = true;
                    return true;
                }

                if (action.IsDone())
                {
                    return false;
                }

                if (!sawBusy && Environment.TickCount64 - started < FetchGraceMs)
                {
                    return true;
                }

                over = true;
                RunnerLog($"Skipped: {action.Label}: {action.WhyUnfinished?.Invoke()}");
                action.Cancel();
                return false;
            },
            IsDone = () => over || action.IsDone(),
            WhyUnfinished = null,
            DrivesItself = true,
        };
    }
}
