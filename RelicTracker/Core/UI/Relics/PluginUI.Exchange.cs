using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Collectables;

namespace RelicTracker;

// Upgrade components bought with collectables at a CollectablesShop (Splendorous: Quinnana), then handed to the quest.
public sealed partial class PluginUI
{
    private const uint SplendorousCoffer = 38809;

    private (ExchangeComponent Component, ComponentSource Source)? ExchangeSourceFor(RelicLine line, string stepName, int slot, IReadOnlyList<uint> items)
    {
        if (!catalog.Exchanges.TryGetValue(line.CollectType, out var exchange) || !exchange.Steps.TryGetValue(stepName, out var slots) || slot >= slots.Count)
        {
            return null;
        }

        foreach (var component in slots[slot].Components)
        {
            if (component.Sources.FirstOrDefault(source => items.Contains(source.Collectable)) is { } source)
            {
                return (component, source);
            }
        }

        return null;
    }

    // Gathered extras (hidden shards) go to Gather & Chill; the hand-in at the exchange runs before the upgrade quest.
    // Returns whether anything here is left for the player, so the quest isn't started without its items.
    private bool PlanExchange(RelicLine line, string stepName, int slot, List<StepAction> gathers, List<StepAction> turnIn, List<string> manual)
    {
        if (!catalog.Exchanges.TryGetValue(line.CollectType, out var exchange) || !exchange.Steps.TryGetValue(stepName, out var slots) || slot >= slots.Count)
        {
            return false;
        }

        var blocked = false;

        var entry = slots[slot];
        foreach (var gathered in entry.Gathered)
        {
            var item = gathered.Item;
            var left = gathered.Need - (int)GetOnCharacterItemCount(item);
            if (left <= 0)
            {
                continue;
            }

            var what = $"{left:N0} × {ItemDisplayNames.Resolve(item, string.Empty)}";
            if (GatherChillIpc.IsReady && GatherChillIpc.CanGather(item))
            {
                gathers.Add(new(
                    Loc.Format(RelicsStrings.RunnerGather, what),
                    () => GatherChillIpc.TryStartJob(item, (uint)left, out var error) ? null : error,
                    GatherChillIpc.IsOwnJobActive,
                    () => GetOnCharacterItemCount(item) >= gathered.Need,
                    () => GatherChillIpc.TryCancelJob(out _)));
            }
            else
            {
                manual.Add(Loc.Format(RelicsStrings.RunnerManualGet, what));
                blocked = true;
            }
        }

        bool ComponentsIn() => entry.Components.All(component => GetOnCharacterItemCount(component.Item) >= component.Need);
        if (entry.Components.Count == 0 || ComponentsIn())
        {
            return blocked;
        }

        if (!MappingTheRealmIpc.IsReady || !TextAdvanceIpc.IsEnabled)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, RelicsStrings.RunnerHandInCollectables, !MappingTheRealmIpc.IsReady ? "MappingTheRealm" : "TextAdvance"));
            return true;
        }

        var shopName = SheetText<Lumina.Excel.Sheets.CollectablesShop>(exchange.Shop, row => row.Name);
        List<HandInSource> sources = [.. entry.Components.SelectMany(component => component.Sources.Select(source =>
            new HandInSource(source.Collectable, () => GetOnCharacterItemCount(component.Item) >= component.Need ? 0 : CollectableCount(source.Collectable, source.MinCollectability))))];
        CollectableHandIn? run = null;
        // Hand-ins go before the upgrade quest; the swap-out stays right before the quest.
        turnIn.Insert(0, new(
            RelicsStrings.RunnerHandInCollectables,
            () =>
            {
                var npc = new GameTradeWorld(exchange.Npc, exchange.Territory, skipTalk: true);
                run = new(new GameCollectablesWorld(npc), () => Environment.TickCount64,
                    () => new TalkTrade(npc, () => Environment.TickCount64, entry => string.Equals(entry, shopName, StringComparison.OrdinalIgnoreCase),
                        string.Empty, null, () => new GameCollectablesWorld(npc).ShopOpen),
                    slot, sources, ComponentsIn);
                run.Start();
                return null;
            },
            () =>
            {
                run?.Update();
                return run is { Finished: false };
            },
            ComponentsIn,
            () => run?.Abort(),
            null,
            () => run is { Failure: not HandInFailure.None } failed ? HandInFailureText(failed) : RelicsStrings.HandInNotEnough));
        return blocked;
    }

    private static string HandInFailureText(CollectableHandIn run) => run.Failure switch
    {
        HandInFailure.Open => run.Detail ?? RelicsStrings.HandInCouldntOpen,
        HandInFailure.NoRow => RelicsStrings.HandInNoRow,
        HandInFailure.Question => RelicsStrings.HandInWouldLose,
        _ => RelicsStrings.HandInStuck,
    };
}
