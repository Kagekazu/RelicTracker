using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Collectables;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private sealed record ToolLine(uint Coffer, string BaseToolCurrency, string? EquipToGatherFrom);

    private static readonly Dictionary<string, ToolLine> ToolLines = new()
    {
        ["Splendorous Tools"] = new(38809, "Scrips", null),
        ["Skysteel Tools"] = new(29679, "Gil", "Augmented Dragonsung"),
        [LucisToolShortcut.CollectType] = new(0, "Gil", null),
    };

    private ExchangeSlot? ExchangeSlotFor(RelicLine line, string stepName, int slot, out ExchangeStep step)
    {
        step = null!;
        if (!catalog.Exchanges.TryGetValue(line.CollectType, out var exchange) || !exchange.Steps.TryGetValue(stepName, out var found) || slot >= found.Slots.Count)
        {
            return null;
        }

        step = found;
        return found.Slots[slot];
    }

    private (ExchangeComponent Component, ComponentSource Source)? ExchangeSourceFor(RelicLine line, string stepName, int slot, IReadOnlyList<uint> items)
    {
        if (ExchangeSlotFor(line, stepName, slot, out _) is not { } entry)
        {
            return null;
        }

        foreach (var component in entry.Components)
        {
            if (component.Sources.FirstOrDefault(candidate => items.Contains(candidate.Collectable)) is { } source)
            {
                return (component, source);
            }
        }

        return null;
    }

    private ItemExchange? ItemExchangeFor(RelicLine line, string stepName, int slot, IReadOnlyList<uint> items) =>
        ExchangeSlotFor(line, stepName, slot, out _)?.ItemExchanges.FirstOrDefault(trade => items.Contains(trade.CostItem));

    // Gathered extras (hidden shards) go to Gather & Chill; the hand-in at the exchange runs before the upgrade quest.
    // Returns whether anything here is left for the player, so the quest isn't started without its items.
    private bool PlanExchange(RelicLine line, string stepName, int slot, List<StepAction> gathers, List<StepAction> turnIn, List<string> manual)
    {
        if (ExchangeSlotFor(line, stepName, slot, out var exchange) is not { } entry)
        {
            return false;
        }

        var blocked = false;
        foreach (var gathered in entry.Gathered)
        {
            var item = gathered.Item;
            var left = gathered.Need - (int)GetOnCharacterItemCount(item);
            if (left <= 0)
            {
                continue;
            }

            var what = $"{left:N0} × {ItemDisplayNames.Resolve(item)}";
            if (GatherChillIpc.IsReady && GatherChillIpc.CanGather(item))
            {
                gathers.Add(GatherAction(item, (uint)left, what, () => GetOnCharacterItemCount(item) >= gathered.Need));
            }
            else
            {
                manual.Add(Loc.Format(RelicsStrings.RunnerManualGet, what));
                blocked = true;
            }
        }

        var tradesIn = entry.ItemExchanges.Count == 0 || entry.ItemExchanges.All(trade => GetOnCharacterItemCount(trade.Item) >= trade.Need);
        bool ComponentsIn() => entry.Components.All(component => GetOnCharacterItemCount(component.Item) >= component.Need);
        var componentsIn = entry.Components.Count == 0 || ComponentsIn();
        if (componentsIn && tradesIn)
        {
            return blocked;
        }

        if (MissingForTalk() is { } missing)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, RelicsStrings.RunnerHandInCollectables, missing));
            return true;
        }

        foreach (var trade in entry.ItemExchanges.Where(trade => GetOnCharacterItemCount(trade.Item) < trade.Need))
        {
            turnIn.Insert(0, ItemExchangeAction(trade));
        }

        if (componentsIn)
        {
            return blocked;
        }

        List<HandInSource> sources = [.. entry.Components.SelectMany(component => component.Sources.Select(source =>
            new HandInSource(source.Collectable, () => GetOnCharacterItemCount(component.Item) >= component.Need ? 0 : CollectableCount(source.Collectable, source.MinCollectability))))];
        // Hand-ins go before the upgrade quest; the swap-out stays right before the quest.
        turnIn.Insert(0, HandInAction(exchange.Npc, exchange.Territory, exchange.Shop, slot, sources, ComponentsIn));
        return blocked;
    }

    private static StepAction HandInAction(uint npcId, uint territory, uint shop, int tab, IReadOnlyList<HandInSource> sources, Func<bool> done)
    {
        var shopName = SheetText<Lumina.Excel.Sheets.CollectablesShop>(shop, row => row.Name);
        return RunAction(
            RelicsStrings.RunnerHandInCollectables,
            () =>
            {
                var npc = new GameTradeWorld(npcId, territory, skipTalk: true);
                return new CollectableHandIn(new GameCollectablesWorld(npc), () => Environment.TickCount64,
                    () => new TalkTrade(npc, () => Environment.TickCount64, entry => string.Equals(entry, shopName, StringComparison.OrdinalIgnoreCase),
                        string.Empty, null, () => new GameCollectablesWorld(npc).ShopOpen),
                    tab, sources, done);
            },
            done,
            HandInFailureText);
    }

    private StepAction ItemExchangeAction(ItemExchange trade)
    {
        var shopName = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.SpecialShop>().GetRowOrDefault(trade.Shop)?.Name.ToString() ?? string.Empty;
        bool Received() => GetOnCharacterItemCount(trade.Item) >= trade.Need;

        int Wanted()
        {
            var left = (trade.Need - (int)GetOnCharacterItemCount(trade.Item) + trade.ReceiveCount - 1) / trade.ReceiveCount;
            return Math.Min(left, (int)GetOnCharacterItemCount(trade.CostItem) / trade.CostCount);
        }

        var getCost = Loc.Format(RelicsStrings.RunnerManualGet, ItemDisplayNames.Resolve(trade.CostItem));
        var exchange = RunAction(
            Loc.Format(RelicsStrings.RunnerTradeFor, ItemDisplayNames.Resolve(trade.Item)),
            () => new TradeExchange(new GameTradeWorld(trade.Npc, trade.Territory), () => Environment.TickCount64,
                entry => string.Equals(entry, shopName, StringComparison.OrdinalIgnoreCase), trade.Item, Received, Wanted, IsHarmlessTradeQuestion),
            Received,
            run => TradeFailureText(run.Failure, run.Detail) ?? getCost);
        return exchange with { Start = () => Wanted() <= 0 ? getCost : exchange.Start() };
    }

    private static string HandInFailureText(CollectableHandIn run) => run.Failure switch
    {
        HandInFailure.Open => run.Detail ?? RelicsStrings.HandInCouldntOpen,
        HandInFailure.NoRow => RelicsStrings.HandInNoRow,
        HandInFailure.Question => RelicsStrings.HandInWouldLose,
        HandInFailure.None => RelicsStrings.HandInNotEnough,
        _ => RelicsStrings.HandInStuck,
    };
}
