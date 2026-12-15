using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Retainers;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private sealed record RestockPlan(List<RetainerRequest> Requests, List<string> Names, List<string> Elsewhere);

    private static RetainerRestock? _leavingBell;

    private static bool IsTakeable(StoredItem stored) => stored.RetainerId != 0 && stored.ContainerType is "RetainerBag" or "RetainerCrystals";

    // Without collectable copies, as the retainer run counts them.
    private static uint BagCount(uint itemId, bool hq) => hq ? GetOnCharacterHqCount(itemId) : GetOnCharacterItemCount(itemId) - CollectableCount(itemId, 1);

    // Counted as owned, but crafts and turn-ins only see the bags.
    private RestockPlan PlanRestock(RelicLine line, string stepName, int slot)
    {
        List<(StepItem Item, uint ItemId, uint Target)> wanted = [];
        foreach (var item in GetStepItems(line, stepName, slot))
        {
            uint[] ids = [.. (item.ItemIds ?? []).Where(id => id != 0)];
            if (ids.Length == 0 || item.IsScrip || item.Need <= item.OwnedQuestCredit || ExchangeSourceFor(line, stepName, slot, ids) is not null)
            {
                continue;
            }

            var share = (item.Need - item.OwnedQuestCredit + (uint)ids.Length - 1) / (uint)ids.Length;
            wanted.AddRange(ids.Where(id => BagCount(id, item.Hq) < share).Select(id => (item, id, share)));
        }

        RestockPlan plan = new([], [], []);
        var stored = MogVaultIpc.Locations(CharacterScope.CurrentContentId, [.. wanted.Select(entry => entry.ItemId).Distinct()]);
        foreach (var (item, id, target) in wanted)
        {
            var bags = BagCount(id, item.Hq);
            var matching = stored.Where(entry => entry.ItemId == id && (entry.Hq || !item.Hq)).ToList();
            var take = (uint)Math.Min(target - bags, matching.Where(IsTakeable).Sum(entry => entry.Quantity));
            var name = ItemDisplayNames.Resolve(id, item.Name);
            if (take > 0)
            {
                plan.Requests.Add(new(id, item.Hq, bags + take));
                plan.Names.Add($"{take:N0} × {name}");
            }

            var elsewhere = Math.Min(target - bags - take,
                matching.Where(entry => entry.ContainerType is "Saddlebag" or "PremiumSaddlebag" or "RetainerMarket").Sum(entry => entry.Quantity));
            if (elsewhere > 0)
            {
                plan.Elsewhere.Add($"{elsewhere:N0} × {name}");
            }
        }

        return plan;
    }

    // An accepted quest may have taken the old relic already; then only a copy seen in storage counts.
    private static bool PlanOldRelic(RelicLine line, int slot, int tier, uint quest, StepTrade? trade, List<StepAction> fetch, List<string> manual)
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

        List<string> tasks = [];
        if (elsewhere.Length > 0)
        {
            tasks.Add(Loc.Format(RelicsStrings.RunnerOldRelicStored, Names(elsewhere)));
        }

        if (buyByHand)
        {
            tasks.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, Loc.Format(RelicsStrings.RunnerManualBuy, Names(buy), gil), "Knightshopper"));
        }

        if (gone.Length > 0)
        {
            tasks.Add(Loc.Format(RelicsStrings.RunnerOldRelicGone, Names(gone)));
        }

        if (buyByHand || gone.Length > 0)
        {
            tasks.Add(RelicsStrings.RunnerOldRelicGoneStops);
        }

        manual.InsertRange(0, tasks);
        return tasks.Count == 0;
    }

    private static StepAction RestockAction(IReadOnlyList<string> names, Func<List<RetainerRequest>> plan)
    {
        RetainerRestock? run = null;
        List<RetainerRequest> requests = [];
        return RunAction(
            Loc.Format(RelicsStrings.RunnerTakeFromRetainers, string.Join(", ", names)),
            () =>
            {
                _leavingBell?.Abort();
                requests = plan();
                var stock = MogVaultIpc.Locations(CharacterScope.CurrentContentId, [.. requests.Select(request => request.Item).Distinct()])
                    .Where(IsTakeable).Select(entry => new RetainerStock(entry.RetainerId, entry.ItemId, entry.Hq, entry.Quantity));
                return run = new RetainerRestock(new GameRetainerWorld { Stock = [.. stock] }, () => Environment.TickCount64, requests);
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
        };
    }
}
