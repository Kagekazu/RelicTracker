using Genesis;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Materials;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Retainers;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private sealed record RestockPlan(List<RetainerRequest> Requests, List<string> Names, List<string> Saddlebag, List<string> Market, Dictionary<uint, uint> Found);

    private sealed record WantedItem(string Name, uint ItemId, bool Hq, uint Target, bool OneTime);

    private (RelicLine Line, long Stamp, RestockPlan Plan)? lineRestock;

    private static RetainerRestock? _leavingBell;

    private static bool IsTakeable(StoredItem stored) => stored.RetainerId != 0 && stored.ContainerType is "RetainerBag" or "RetainerCrystals";

    // Without collectable copies, as the retainer run counts them.
    private static uint BagCount(uint itemId, bool hq) => hq ? GetOnCharacterHqCount(itemId) : GetOnCharacterItemCount(itemId) - CollectableCount(itemId, 1);

    private static RestockPlan AddRestock(Func<RestockPlan> plan, List<StepAction> actions, List<ManualStep> manual)
    {
        var stored = plan();
        if (stored.Requests.Count > 0 && MappingTheRealmIpc.IsReady)
        {
            actions.Add(RestockAction(stored.Names, () => plan().Requests));
        }
        else if (stored.Requests.Count > 0)
        {
            manual.Add(NeedsPlugin(Loc.Format(RelicsStrings.RunnerTakeFromRetainers, string.Join(", ", stored.Names)), "MappingTheRealm"));
        }

        if (stored.Saddlebag.Count > 0)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerTakeFromSaddlebag, string.Join(", ", stored.Saddlebag)));
        }

        if (stored.Market.Count > 0)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerTakeFromMarket, string.Join(", ", stored.Market)));
        }

        return stored;
    }

    private void DrawRestockButton(RelicLine line)
    {
        var now = Environment.TickCount64;
        if (lineRestock is not { } cached || cached.Line != line || now - cached.Stamp >= StagePlanRefreshMs)
        {
            lineRestock = cached = (line, now, PlanLineRestock(line));
        }

        if (cached.Plan.Requests.Count == 0)
        {
            return;
        }

        using var id = ImRaii.PushId("restock");
        using var card = Widgets.Card();
        var names = string.Join(", ", cached.Plan.Names);
        if (!MappingTheRealmIpc.IsReady)
        {
            Widgets.TextWrapped(NeedsPlugin(Loc.Format(RelicsStrings.RunnerTakeFromRetainers, names), "MappingTheRealm").Text, MutedColor);
            return;
        }

        DrawRunButton(MaterialsStrings.TakeFromRetainers, $"{GameText.Name(line.CollectType)}: {MaterialsStrings.TakeFromRetainers}",
            () => [RestockAction(cached.Plan.Names, () => PlanLineRestock(line).Requests)], sameLine: false);
        Widgets.TextWrapped(names, MutedColor);
    }

    private RestockPlan PlanLineRestock(RelicLine line)
    {
        var ownership = GetOwnership();
        var skipped = LucisToolShortcut.SkippedSlots(line, ownership, config.LucisFirstJob);
        return PlanRestock(
        [
            .. Enumerable.Range(0, line.JobList.Count)
                .Select(slot => (Slot: slot, Tier: CurrentStepTier(line, slot, ownership)))
                .Where(job => job.Tier < VisibleTierCount(line) && !skipped.Contains(job.Slot) && (job.Tier > 0 || IsOnJob(line.JobList[job.Slot])))
                .SelectMany(job => Wanted(line, line.StepName(job.Tier), job.Slot,
                    [.. GetStepItems(line, line.StepName(job.Tier), job.Slot), .. StageMateria(line, line.StepName(job.Tier), job.Slot)]))
                .GroupBy(item => (item.ItemId, item.Hq))
                .Select(group => group.First() with
                {
                    Target = (uint)group.Where(item => !item.OneTime).Sum(item => item.Target) + group.Where(item => item.OneTime).Select(item => item.Target).DefaultIfEmpty().Max(),
                }),
        ]);
    }

    private List<WantedItem> Wanted(RelicLine line, string stepName, int slot, IEnumerable<StepItem> items)
    {
        List<WantedItem> wanted = [];
        foreach (var item in items)
        {
            uint[] ids = [.. (item.ItemIds ?? []).Where(id => id != 0)];
            if (ids.Length == 0 || item.IsScrip || item.Need <= item.OwnedQuestCredit || ExchangeSourceFor(line, stepName, slot, ids) is not null)
            {
                continue;
            }

            var share = (item.Need - item.OwnedQuestCredit + (uint)ids.Length - 1) / (uint)ids.Length;
            wanted.AddRange(ids.Select(id => new WantedItem(item.Name, id, item.Hq, share, item.OneTime)));
        }

        return wanted;
    }

    private static RestockPlan PlanRestock(IReadOnlyList<WantedItem> items)
    {
        WantedItem[] wanted = [.. items.Where(item => BagCount(item.ItemId, item.Hq) < item.Target)];

        RestockPlan plan = new([], [], [], [], []);
        var stored = MogVaultIpc.Locations(CharacterScope.CurrentContentId, [.. wanted.Select(entry => entry.ItemId).Distinct()]);
        foreach (var (itemName, id, hq, target, _) in wanted)
        {
            var bags = BagCount(id, hq);
            var matching = stored.Where(entry => entry.ItemId == id && (entry.Hq || !hq)).ToList();
            var take = (uint)Math.Min(target - bags, matching.Where(IsTakeable).Sum(entry => entry.Quantity));
            var name = ItemDisplayNames.Resolve(id, itemName);
            if (take > 0)
            {
                plan.Requests.Add(new(id, hq, bags + take));
                plan.Names.Add($"{take:N0} × {name}");
            }

            var (saddlebag, market) = OtherStorage.Find(matching, target - bags - take);
            if (saddlebag > 0)
            {
                plan.Saddlebag.Add($"{saddlebag:N0} × {name}");
            }

            plan.Market.AddRange(market.Select(entry => $"{entry.Amount:N0} × {name}" + (entry.Retainer.Length > 0 ? $" ({entry.Retainer})" : string.Empty)));
            plan.Found[id] = take + saddlebag + (uint)market.Sum(entry => entry.Amount);
        }

        return plan;
    }

    // An accepted quest may have taken the old relic already; then only a copy seen in storage counts.
    private static bool PlanOldRelic(RelicLine line, int slot, int tier, uint quest, StepTrade? trade, List<StepAction> fetch, List<ManualStep> manual)
    {
        if (tier <= 0 || line.RelicId(slot, tier - 1) is not (var old and not 0))
        {
            return true;
        }

        var excel = Svc.Data.Excel;
        uint[] taken = [old, .. OldRelic.Taken(excel, old, trade is not null && slot < trade.Slots.Count ? trade.Slots[slot].Shop : 0, quest)];
        var mustHave = trade is not null || (quest != 0 && taken.Length > 1 && !IsQuestAccepted(quest + 65536u));
        static bool OnCharacter(uint id) => GetOnCharacterItemCount(id) > 0;
        static bool SeenInStorage(uint id) => MogVaultIpc.GetOwnedCount(id) > 0;
        uint[] stored =
        [
            .. OldRelic.Missing(taken, mustHave, OnCharacter, SeenInStorage),
            .. OldRelic.Missing([OldRelic.ZodiacShield(excel, old)], false, OnCharacter, SeenInStorage),
        ];

        uint[] atRetainers = stored.Length == 0 || !MappingTheRealmIpc.IsReady
            ? []
            : [.. MogVaultIpc.Locations(CharacterScope.CurrentContentId, stored).Where(IsTakeable).Select(entry => entry.ItemId).Distinct()];
        if (atRetainers.Length > 0)
        {
            fetch.Add(RestockAction([.. atRetainers.Select(id => ItemDisplayNames.Resolve(id))],
                () => [.. atRetainers.Where(id => !OnCharacter(id)).Select(id => new RetainerRequest(id, false, 1))]));
        }

        // Only Zodiac: a Skysteel base tool is sold too, for 80,000 gil.
        var (elsewhere, buy, gone) = OldRelic.Sort(stored.Except(atRetainers), id => !MogVaultIpc.IsReady || SeenInStorage(id),
            id => line.CollectType == ZodiacLine && SoldForGil(id));
        static string Names(IEnumerable<uint> ids) => string.Join(", ", ids.Select(id => ItemDisplayNames.Resolve(id)));
        var gil = KnightshopperIpc.CurrencyLabel(KnightshopperCurrency.Gil);
        var buyByHand = buy.Length > 0 && !KnightshopperIpc.IsReady;
        if (buy.Length > 0 && !buyByHand)
        {
            fetch.Add(KnightshopperAction(Loc.Format(RelicsStrings.RunnerBuy, Names(buy), gil), KnightshopperCurrency.Gil,
                () => [.. buy.Where(id => !OnCharacter(id)).Select(id => (id, 1u))], () => buy.All(OnCharacter)));
        }

        List<ManualStep> tasks = [];
        if (elsewhere.Length > 0)
        {
            tasks.Add(Loc.Format(RelicsStrings.RunnerOldRelicStored, Names(elsewhere)));
        }

        if (buyByHand)
        {
            tasks.Add(NeedsPlugin(Loc.Format(RelicsStrings.RunnerManualBuy, Names(buy), gil), "Knightshopper"));
        }

        if (gone.Length > 0)
        {
            tasks.Add(Loc.Format(RelicsStrings.RunnerOldRelicGone, Names(gone)));
        }

        if (buyByHand || gone.Length > 0)
        {
            tasks.Add(new(RelicsStrings.RunnerOldRelicGoneStops, Kind: ManualKind.OldRelicGone));
        }

        manual.InsertRange(0, tasks);
        return tasks.Count == 0;
    }

    private static StepAction RestockAction(IReadOnlyList<string> names, Func<List<RetainerRequest>> plan)
    {
        RetainerRestock? run = null;
        List<RetainerRequest> requests = [];
        return AtHome(RunAction(
            Loc.Format(RelicsStrings.RunnerTakeFromRetainers, string.Join(", ", names)),
            () =>
            {
                _leavingBell?.Abort();
                requests = plan();
                var stock = MogVaultIpc.Locations(CharacterScope.CurrentContentId, [.. requests.Select(request => request.Item).Distinct()])
                    .Where(IsTakeable).Select(entry => new RetainerStock(entry.RetainerId, entry.ItemId, entry.Hq, entry.Quantity));
                return run = new RetainerRestock(new GameRetainerWorld { Stock = [.. stock] }, MappingTheRealmIpc.TripClock, requests);
            },
            () => (run is null ? plan() : requests).All(request => BagCount(request.Item, request.Hq) >= request.Target),
            failed => failed.Failure switch
            {
                RestockFailure.Travel => failed.Detail ?? RelicsStrings.RestockCouldntReachBell,
                RestockFailure.NoBell => RelicsStrings.RestockBellDidntOpen,
                RestockFailure.Window => RelicsStrings.RestockWindowStuck,
                RestockFailure.NotReceived => RelicsStrings.RestockItemsDidntArrive,
                _ => RelicsStrings.RestockNotEnough,
            }) with
        {
            // Not an abort: the retainer windows still have to be closed one by one.
            Cancel = () =>
            {
                run?.Leave();
                _leavingBell = run;
            },
        });
    }
}
