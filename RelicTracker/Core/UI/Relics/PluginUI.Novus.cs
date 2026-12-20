using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using RelicTracker.Framework;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Scrolls;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const uint Hubairtin = 1009151;
    private const uint CentralThanalan = 141;
    private const uint ScrollTalk = 721067;
    private const string ScrollScript = "custom/001/CmnDefRelicWeapon030GetReplica_00171";
    private const uint ObtainScrollRow = 1; // "Obtain a sphere scroll."; the entry after it removes infusions
    private const uint ScrollQuestionRow = 11;
    private const uint InfusionRiskRow = 2489; // "If the infusion fails you will lose the materia but not the alexandrite. Proceed?"

    private static int HeldCount(uint item) => (int)GetOnCharacterItemCount(item);

    private static int[] InfusedInto(SphereScroll scroll) => ZodiacProgress.ScrollStats(scroll.Item) ?? new int[scroll.Stats.Count];

    private static bool IsFull(SphereScroll scroll) => InfusedInto(scroll).Sum() >= scroll.Limit;

    private int[]? ScrollTargets(SphereScroll scroll)
    {
        bool Allowed(uint stat) => config.NovusStats.Count == 0 || config.NovusStats.Contains(stat);
        var infused = InfusedInto(scroll);
        var plans = config.CurrentCharacterProgress().NovusPlans;
        if (plans.TryGetValue(scroll.Item, out var kept) && ScrollPlan.StillFits(scroll.Stats, infused, kept, scroll.Limit, Allowed))
        {
            return kept;
        }

        var targets = ScrollPlan.Targets(scroll.Stats, infused, scroll.Limit, Allowed, HeldCount, fewestStats: config.NovusStats.Count == 0);
        if (targets is not null && BagsLoaded())
        {
            plans[scroll.Item] = targets;
            config.OnSettingChanged();
        }

        return targets;
    }

    private static unsafe bool BagsLoaded()
    {
        var inventory = InventoryManager.Instance();
        var bag = inventory == null ? null : inventory->GetInventoryContainer(InventoryType.Inventory1);
        return CharacterScope.CurrentContentId != 0 && bag != null && bag->IsLoaded;
    }

    private void ForgetNovusPlans()
    {
        foreach (var progress in config.ProgressByCharacter.Values)
        {
            progress.NovusPlans.Clear();
        }

        stageMateria = null;
        InvalidateStagePlan();
        InvalidateShoppingCache();
    }

    private static List<SphereScroll> ScrollsFor(RelicLine line, int slot) =>
        [.. NovusOf(line, slot).Select(novus => SphereScrolls.Of(Svc.Data.Excel, novus)).OfType<SphereScroll>()];

    private (int Slot, long Stamp, StepItem[] Items)? stageMateria;

    private StepItem[] StageMateria(RelicLine line, string stepName, int slot)
    {
        if (stepName != "Novus")
        {
            return [];
        }

        var stamp = OwnedCountRefreshStamp();
        if (stageMateria is not { } cached || cached.Slot != slot || cached.Stamp != stamp)
        {
            stageMateria = cached = (slot, stamp,
            [
                .. NovusMateriaRows(line, [slot], CreateOwnedLookup()).Select(row => new StepItem(
                    row.DisplayMaterial, row.ObtainLabel, row.Need, row.OwnedInventory, 0, true, Obtain: row.Obtain, ObtainVia: row.ObtainVia, ItemId: row.ItemId, ItemIds: [row.ItemId])),
            ]);
        }

        return cached.Items;
    }

    private List<ShoppingMaterialRow> NovusMateriaRows(RelicLine line, IEnumerable<int> slots, Func<uint, uint> ownedLookup)
    {
        var tier = line.Steps.IndexOf("Novus");
        if (tier < 0)
        {
            return [];
        }

        var ownership = GetOwnership();
        List<SphereScroll> scrolls = [.. slots.Where(slot => CurrentStepTier(line, slot, ownership) == tier).SelectMany(slot => ScrollsFor(line, slot))];
        var grades = scrolls.SelectMany(scroll => scroll.Stats).SelectMany(stat => stat.Materia.Select((materia, grade) => (materia, grade)))
            .Distinct().ToDictionary(entry => entry.materia, entry => entry.grade);
        return
        [
            .. NeededMateria(scrolls, ScrollPlan.SafeNeeds).OrderBy(entry => grades[entry.Key]).ThenBy(entry => entry.Key).Select(entry => new ShoppingMaterialRow
            {
                Step = "Novus",
                StepOrder = tier,
                Material = GameSheets.English<Item>().GetRow(entry.Key).Name.ToString(),
                DisplayMaterial = ItemDisplayNames.Resolve(entry.Key),
                ItemId = entry.Key,
                Need = (uint)entry.Value,
                OwnedInventory = ownedLookup(entry.Key),
                OwnedQuestCredit = 0,
                Resolved = true,
                Obtain = "buy",
                ObtainVia = "Market Board",
                ForSteps = ["Novus"],
            }),
        ];
    }

    private bool PlanScrolls(RelicLine line, int slot, List<StepAction> turnIn, List<string> manual)
    {
        var scrolls = ScrollsFor(line, slot);
        if (scrolls.All(IsFull))
        {
            return true;
        }

        foreach (var scroll in scrolls.Where(scroll => ZodiacProgress.ScrollStats(scroll.Item) is null))
        {
            if (GetScrollAction(scroll.Item, manual) is not { } get)
            {
                return false;
            }

            turnIn.Add(get);
        }

        if (scrolls.Any(scroll => ScrollTargets(scroll) is null))
        {
            manual.Add(RelicsStrings.NovusStatsTooFew);
            return false;
        }

        var stored = AddRestock(() => PlanRestock(Wanted(line, "Novus", slot, StageMateria(line, "Novus", slot))), turnIn, manual);
        var toBuy = MissingMateria(scrolls, ScrollPlan.SafeNeeds, materia => HeldCount(materia) + (int)stored.Found.GetValueOrDefault(materia));
        var fetched = MappingTheRealmIpc.IsReady ? stored.Requests.ToDictionary(request => request.Item, request => (int)request.Target) : [];
        var complete = MissingMateria(scrolls, ScrollPlan.Needs, materia => fetched.GetValueOrDefault(materia, HeldCount(materia))).Count == 0;
        turnIn.Add(InfuseAction(scrolls, !complete));
        if (toBuy.Count > 0)
        {
            manual.Add(MissingMateriaText(toBuy));
        }

        return complete;
    }

    private StepAction? GetScrollAction(uint scroll, List<string> manual)
    {
        var name = ItemDisplayNames.Resolve(scroll);
        var what = Loc.Format(RelicsStrings.RunnerTradeFor, name);
        if (MissingForTalk() is { } plugin)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, what, plugin));
            return null;
        }

        var talk = SheetText<CustomTalk>(ScrollTalk, row => row.MainOption);
        if (talk.Length == 0 || ScriptRow(ScrollScript, ObtainScrollRow) is not { } obtain || ScriptRow(ScrollScript, ScrollQuestionRow) is not { } question)
        {
            manual.Add(what);
            return null;
        }

        bool Received() => ZodiacProgress.ScrollStats(scroll) is not null;
        return RunAction(
            what,
            () => new TalkTrade(new GameTradeWorld(Hubairtin, CentralThanalan, skipTalk: true), () => Environment.TickCount64,
                entry => string.Equals(entry, talk, StringComparison.OrdinalIgnoreCase) || TextMatches(obtain, entry),
                SheetText<Item>(scroll, row => row.Name), shown => TextMatches(question, shown), Received, menuHandler: ScrollTalk),
            Received,
            run => TalkFailureText(run, name));
    }

    private StepAction InfuseAction(IReadOnlyList<SphereScroll> scrolls, bool partly)
    {
        ScrollStep? Next()
        {
            if (HeldCount(Alexandrite) == 0)
            {
                return null;
            }

            foreach (var scroll in scrolls.Where(scroll => !IsFull(scroll)))
            {
                if (ScrollTargets(scroll) is { } targets && ScrollPlan.Next(scroll.Stats, InfusedInto(scroll), targets, HeldCount) is var (materia, entry))
                {
                    return new(scroll.Item, materia, entry);
                }
            }

            return null;
        }

        bool IsRisk(string question) => Svc.Data.GetExcelSheet<Addon>().GetRowOrDefault(InfusionRiskRow)?.Text is { } risk && TextMatches(risk, question);
        return RunAction(
            Loc.Format(RelicsStrings.RunnerInfuseScroll, string.Join(", ", scrolls.Select(scroll => ItemDisplayNames.Resolve(scroll.Item)))),
            () => new ScrollInfusion(new GameScrollWorld(IsRisk, HeldCount), () => Environment.TickCount64, Next, RunnerLog),
            () => scrolls.All(IsFull) || (partly && Next() is null),
            run => InfusionFailureText(run, scrolls),
            _ => string.Join("\n", scrolls.Select(scroll => $"{ItemDisplayNames.Resolve(scroll.Item)}: {InfusedInto(scroll).Sum():N0} / {scroll.Limit:N0}")));
    }

    private string InfusionFailureText(ScrollInfusion run, IReadOnlyList<SphereScroll> scrolls) => run.Failure switch
    {
        InfusionFailure.Question => Loc.Format(RelicsStrings.TradeGameAsked, run.Detail ?? string.Empty),
        InfusionFailure.None when HeldCount(Alexandrite) == 0 => Loc.Format(RelicsStrings.RunnerManualGet, ItemDisplayNames.Resolve(Alexandrite)),
        InfusionFailure.None when MissingMateria(scrolls, ScrollPlan.SafeNeeds, HeldCount) is { Count: > 0 } missing => MissingMateriaText(missing),
        _ => RelicsStrings.NovusInfusionStopped,
    };

    private Dictionary<uint, int> NeededMateria(
        IReadOnlyList<SphereScroll> scrolls, Func<IReadOnlyList<ScrollStat>, IReadOnlyList<int>, IReadOnlyList<int>, Dictionary<uint, int>> amounts) =>
        scrolls.Where(scroll => !IsFull(scroll))
            .SelectMany(scroll => ScrollTargets(scroll) is { } targets ? amounts(scroll.Stats, InfusedInto(scroll), targets) : [])
            .GroupBy(entry => entry.Key)
            .ToDictionary(entries => entries.Key, entries => entries.Sum(entry => entry.Value));

    private Dictionary<uint, int> MissingMateria(
        IReadOnlyList<SphereScroll> scrolls, Func<IReadOnlyList<ScrollStat>, IReadOnlyList<int>, IReadOnlyList<int>, Dictionary<uint, int>> amounts, Func<uint, int> have) =>
        NeededMateria(scrolls, amounts).Where(entry => entry.Value > have(entry.Key)).ToDictionary(entry => entry.Key, entry => entry.Value - have(entry.Key));

    private static string MissingMateriaText(Dictionary<uint, int> missing) => Loc.Format(
        RelicsStrings.NovusMateriaMissing, string.Join(", ", missing.OrderBy(entry => entry.Key).Select(entry => $"{entry.Value:N0} × {ItemDisplayNames.Resolve(entry.Key)}")));

    private static string StatName(uint stat) => GameText.Sheet<BaseParam>().GetRowOrDefault(stat)?.Name.ExtractText() ?? string.Empty;

    private static IEnumerable<uint> NovusStatChoices() =>
        Svc.Data.GetExcelSheet<Relic3Materia>().Where(row => row.RowId != 0).Select(row => Svc.Data.GetExcelSheet<Materia>().GetRow(row.Unknown0).BaseParam.RowId);
}
