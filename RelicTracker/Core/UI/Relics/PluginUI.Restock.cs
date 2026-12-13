using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Retainers;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private sealed record RestockPlan(List<RetainerRequest> Requests, List<string> Names, List<string> Elsewhere);

    private static RetainerRestock? leavingBell;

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

    private static StepAction RestockAction(IReadOnlyList<string> names, Func<List<RetainerRequest>> plan)
    {
        RetainerRestock? run = null;
        List<RetainerRequest> requests = [];
        return new(
            Loc.Format(RelicsStrings.RunnerTakeFromRetainers, string.Join(", ", names)),
            () =>
            {
                leavingBell?.Abort();
                requests = plan();
                var stock = MogVaultIpc.Locations(CharacterScope.CurrentContentId, [.. requests.Select(request => request.Item).Distinct()])
                    .Where(IsTakeable).Select(entry => new RetainerStock(entry.RetainerId, entry.ItemId, entry.Hq, entry.Quantity));
                run = new(new GameRetainerWorld { Stock = [.. stock] }, () => Environment.TickCount64, requests);
                run.Start();
                return null;
            },
            () =>
            {
                run?.Update();
                return run is { Finished: false };
            },
            () => (run is null ? plan() : requests).All(request => BagCount(request.Item, request.Hq) >= request.Target),
            () =>
            {
                run?.Leave();
                leavingBell = run;
            },
            null,
            () => run?.Failure switch
            {
                RestockFailure.Travel => run.Detail ?? RelicsStrings.RestockCouldntReachBell,
                RestockFailure.NoBell => RelicsStrings.RestockBellDidntOpen,
                RestockFailure.Window => RelicsStrings.RestockWindowStuck,
                RestockFailure.NotReceived => RelicsStrings.RestockItemsDidntArrive,
                _ => RelicsStrings.RestockNotEnough,
            },
            DrivesItself: true);
    }
}
