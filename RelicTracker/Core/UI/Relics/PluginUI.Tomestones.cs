using Dalamud.Game.ClientState.Conditions;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
using RelicTracker.Framework;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const uint PoeticsTomestone = 1;
    private const long DutyExitMs = 30_000;

    private readonly record struct TomestonePick(TomestoneDuty Duty, string Job, int Gearset);

    private uint TomestoneItem(uint tomestone) => catalog.Tomestones?.Items.GetValueOrDefault(tomestone) ?? 0;

    private unsafe uint TomestonesHeld(uint tomestone) =>
        TomestoneItem(tomestone) is var item and not 0 && InventoryManager.Instance() is var inventory && inventory != null ? inventory->GetTomestoneCount(item) : 0;

    private string TomestoneName(uint tomestone) => ItemDisplayNames.Resolve(TomestoneItem(tomestone), string.Empty);

    // The best-geared job that can enter a paying duty, with the chosen duty or else the best-paying one it can enter.
    private TomestonePick? PickTomestoneRun(uint tomestone)
    {
        if (!config.FarmTomestones || !AutoDutyIpc.IsReady || catalog.Tomestones?.Duties.GetValueOrDefault(tomestone) is not { } duties)
        {
            return null;
        }

        var chosen = config.TomestoneDuties.GetValueOrDefault(tomestone);
        TomestoneDuty[] open = [.. duties.Where(duty => IsDutyUnlocked(duty.Content)).OrderByDescending(duty => duty.Content == chosen)];
        foreach (var (job, gearset, itemLevel) in CombatGearsets())
        {
            var level = JobLevel(job);
            if (open.FirstOrDefault(duty => duty.Level <= level && duty.ItemLevel <= itemLevel && AutoDutyIpc.HasPath(duty.Territory)) is { } duty)
            {
                return new(duty, job.ToString(), gearset);
            }
        }

        return null;
    }

    private static unsafe bool IsDutyUnlocked(uint content) =>
        Svc.Data.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault(content) is { } duty && UIState.IsInstanceContentUnlocked(duty.Content.RowId);

    private static unsafe List<(Job Job, int Gearset, int ItemLevel)> CombatGearsets()
    {
        List<(Job Job, int Gearset, int ItemLevel)> result = [];
        var module = RaptureGearsetModule.Instance();
        if (module == null)
        {
            return result;
        }

        var jobs = Svc.Data.GetExcelSheet<ClassJob>();
        foreach (ref var entry in module->Entries)
        {
            if (module->IsValidGearset(entry.Id) && jobs.GetRowOrDefault(entry.ClassJob) is { JobIndex: > 0, IsLimitedJob: false })
            {
                result.Add(((Job)entry.ClassJob, entry.Id, entry.ItemLevel));
            }
        }

        result.Sort((left, right) => right.ItemLevel.CompareTo(left.ItemLevel));
        return result;
    }

    private bool PlanTomestoneRun(uint tomestone, List<StepAction> actions)
    {
        if (PickTomestoneRun(tomestone) is not { } pick)
        {
            return false;
        }

        if (!string.Equals(EnglishJobs.Current, pick.Job, StringComparison.OrdinalIgnoreCase))
        {
            actions.Add(SwitchJobAction(pick.Job, pick.Gearset));
        }

        uint? before = null;
        long? stoppedAt = null;
        bool Paid() => before is { } start && TomestonesHeld(tomestone) > start;
        bool Leaving() => Svc.Condition[ConditionFlag.BoundByDuty] || Svc.Condition[ConditionFlag.BetweenAreas];
        actions.Add(new(
            Loc.Format(RelicsStrings.RunnerFarmTomestones, DutyName(pick.Duty.Content)),
            () =>
            {
                before = TomestonesHeld(tomestone);
                return AutoDutyIpc.TryRun(pick.Duty.Territory, "Support", false, out var error) ? null : error;
            },
            () =>
            {
                if (AutoDutyIpc.IsRunningOurs())
                {
                    stoppedAt = null;
                    return true;
                }

                stoppedAt ??= Environment.TickCount64;
                return (Leaving() || !Paid()) && Environment.TickCount64 - stoppedAt < DutyExitMs;
            },
            () => Paid() && !Leaving(),
            AutoDutyIpc.StopOurs,
            null,
            () => Loc.Format(RelicsStrings.TomestoneRunEndedEarly, DutyName(pick.Duty.Content))));
        return true;
    }

    private void PlanTomestonePurchase(IReadOnlyList<StepItem> items, Func<uint, uint> remaining, List<StepAction> buys, List<string> manual)
    {
        var names = string.Join(", ", items.Select(item => item.Name));
        var label = Loc.Format(RelicsStrings.RunnerBuy, names, KnightshopperIpc.CurrencyLabel(KnightshopperCurrency.Tomestone));
        var tomestone = TomestonePriceOf(items[0].ItemId)?.Tomestone ?? 0;
        (uint ItemId, uint Missing, uint Cost)[] Wanted(Func<StepItem, uint> missing) =>
            [.. items.Select(item => (item.ItemId, missing(item), TomestonePriceOf(item.ItemId) is { } price && price.Tomestone == tomestone ? price.Cost : 0))];
        (uint ItemId, uint Missing, uint Cost)[] StillWanted() => Wanted(item => remaining(item.ItemId));

        var wanted = Wanted(item => item.Need - item.Owned);
        var held = TomestonesHeld(tomestone);
        var owed = Owed(wanted);
        if (wanted.Any(entry => entry.Cost == 0) || PickTomestoneRun(tomestone) is not { } pick)
        {
            if (wanted.All(entry => entry.Cost > 0) && held < owed)
            {
                var affordable = TomestoneBudget.Affordable(wanted, held);
                if (affordable.Count > 0)
                {
                    buys.Add(BuyWithTomestones(label, affordable));
                }

                var task = Loc.Format(RelicsStrings.RunnerNeedTomestones, owed - held, TomestoneName(tomestone), names);
                manual.Add(config.FarmTomestones && !AutoDutyIpc.IsReady ? Loc.Format(RelicsStrings.RunnerNeedsPlugin, task, "AutoDuty") : task);
                return;
            }

            buys.Add(BuyWithTomestones(label, [.. wanted.Select(entry => (entry.ItemId, entry.Missing))]));
            return;
        }

        var runs = TomestoneBudget.RunsLeft(held, owed, pick.Duty.Reward);
        ProgressLoop? loop = null;
        var returnTo = string.Empty;
        (uint Owed, uint Reward, string Duty) last = (owed, pick.Duty.Reward, DutyName(pick.Duty.Content));
        bool Bought() => items.All(item => remaining(item.ItemId) == 0);
        buys.Add(new(
            runs == 0 ? label : Loc.Format(RelicsStrings.RunnerBuyAfterFarming, label, runs, last.Duty),
            () =>
            {
                returnTo = EnglishJobs.Current ?? string.Empty;
                loop = new(() => Environment.TickCount64,
                    () => Bought() && (GearsetFor(returnTo) < 0 || string.Equals(EnglishJobs.Current, returnTo, StringComparison.OrdinalIgnoreCase)),
                    () => TomestoneBudget.Progress(TomestonesHeld(tomestone), Owed(StillWanted())),
                    PlanRound);
                return null;
            },
            () =>
            {
                loop?.Update();
                return loop is { Finished: false };
            },
            Bought,
            () => loop?.Abort(),
            null,
            () => LoopOutcome(loop),
            () => TomestonesHeld(tomestone) is var now && TomestoneBudget.RunsLeft(now, last.Owed, last.Reward) is var left and > 0
                ? Loc.Format(RelicsStrings.RunnerTomestoneStatus, TomestoneName(tomestone), now, last.Owed, left, last.Duty)
                : loop?.CurrentLabel));

        (List<StepAction> Actions, List<string> Manual) PlanRound()
        {
            List<StepAction> actions = [];
            var now = StillWanted();
            var left = Owed(now);
            if (left == 0)
            {
                actions.Add(SwitchJobAction(returnTo, GearsetFor(returnTo)));
                return (actions, []);
            }

            var have = TomestonesHeld(tomestone);
            if (PickTomestoneRun(tomestone) is { } next)
            {
                last = (left, next.Duty.Reward, DutyName(next.Duty.Content));
                if (TomestoneBudget.ShouldFarm(have, left, next.Duty.Reward) && PlanTomestoneRun(tomestone, actions))
                {
                    return (actions, []);
                }
            }

            if (TomestoneBudget.Affordable(now, have) is { Count: > 0 } affordable)
            {
                actions.Add(BuyWithTomestones(label, affordable));
                return (actions, []);
            }

            return (actions, [Loc.Format(RelicsStrings.RunnerNeedTomestones, left - have, TomestoneName(tomestone), names)]);
        }

        static uint Owed(IEnumerable<(uint ItemId, uint Missing, uint Cost)> entries) => (uint)entries.Sum(entry => (long)entry.Missing * entry.Cost);
    }

    private TomestonePrice? TomestonePriceOf(uint itemId) => catalog.Tomestones?.Prices.GetValueOrDefault(itemId);

    // This tab covers every job, so it only spends what is held; null leaves the list as it is when there is nothing to cut it to.
    private List<KnightshopperPurchase>? AffordableTomestones(IReadOnlyList<KnightshopperPurchase> items)
    {
        List<KnightshopperPurchase> result = [];
        foreach (var group in items.GroupBy(item => TomestonePriceOf(item.ItemId)?.Tomestone ?? 0))
        {
            if (group.Key == 0)
            {
                return null;
            }

            var affordable = TomestoneBudget.Affordable(group.Select(item => (item.ItemId, item.Short, TomestonePriceOf(item.ItemId)!.Cost)), TomestonesHeld(group.Key));
            result.AddRange(affordable.Select(entry => group.First(item => item.ItemId == entry.ItemId) with { Short = entry.Amount }));
        }

        return result.Count > 0 ? result : null;
    }

    private static StepAction BuyWithTomestones(string label, IReadOnlyList<(uint ItemId, uint Amount)> amounts)
    {
        (uint ItemId, uint Quantity)[] targets = [.. amounts.Select(entry => (entry.ItemId, GetOnCharacterItemCount(entry.ItemId) + entry.Amount))];
        return KnightshopperAction(label, KnightshopperCurrency.Tomestone, () => targets,
            () => targets.All(target => GetOnCharacterItemCount(target.ItemId) >= target.Quantity));
    }
}
