using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Collectables;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private sealed record ToolLine(uint Coffer, MaterialVia BaseToolCurrency, string? EquipToGatherFrom);

    private static readonly Dictionary<string, ToolLine> ToolLines = new()
    {
        ["Splendorous Tools"] = new(38809, MaterialVia.Scrips, "Augmented"),
        ["Skysteel Tools"] = new(29679, MaterialVia.Gil, "Augmented Dragonsung"),
        [LucisToolShortcut.CollectType] = new(0, MaterialVia.Gil, null),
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

    private bool PlanExchange(RelicLine line, string stepName, int slot, List<GatherTarget> gathers, List<StepAction> turnIn, List<ManualStep> manual)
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
                gathers.Add(new(item, (uint)left, what, () => GetOnCharacterItemCount(item) >= gathered.Need));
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
            manual.Add(NeedsPlugin(RelicsStrings.RunnerHandInCollectables, missing));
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

        // Hand-ins go before the upgrade quest; the swap-out stays right before the quest.
        turnIn.Insert(0, HandInAction(exchange.Npc, exchange.Territory, exchange.Shop, slot, HandInSources(entry), ComponentsIn));
        return blocked;
    }

    private static List<HandInSource> HandInSources(ExchangeSlot entry) => [.. entry.Components.SelectMany(component => component.Sources.Select(source =>
        new HandInSource(source.Collectable, () => GetOnCharacterItemCount(component.Item) >= component.Need ? 0 : CollectableCount(source.Collectable, source.LowestCollectability))))];

    private static uint HeldValue(ComponentSource source) => CollectableValue.Of(source, minimum => CollectableCount(source.Collectable, minimum));

    private StepAction CollectableFishAction(RelicLine line, string stepName, int slot, uint fish, int minCollectability) =>
        CollectAction(line, stepName, slot, fish, RelicsStrings.RunnerFish, amount =>
        {
            var target = CollectableCount(fish, minCollectability) + amount;
            return FishAction(fish, amount, $"{amount:N0} × {ItemDisplayNames.Resolve(fish)}", () => CollectableCount(fish, minCollectability) >= target, minCollectability);
        });

    private StepAction CollectableGatherAction(RelicLine line, string stepName, int slot, uint item) =>
        CollectAction(line, stepName, slot, item, RelicsStrings.RunnerGather, amount =>
        {
            var target = CollectableCount(item, 1) + amount;
            return GatherAction([new(item, amount, $"{amount:N0} × {ItemDisplayNames.Resolve(item)}", () => CollectableCount(item, 1) >= target)]);
        });

    private StepAction CollectAction(RelicLine line, string stepName, int slot, uint item, string label, Func<uint, StepAction> collect)
    {
        var sources = HandInSources(ExchangeSlotFor(line, stepName, slot, out var exchange)!);
        var (component, source) = ExchangeSourceFor(line, stepName, slot, [item])!.Value;
        var handIns = 0;
        uint Left() => StepItemRemaining(line, stepName, slot, item);
        uint Held() => (uint)sources.Sum(entry => entry.Valid());
        int Progress() => (int)(GetOnCharacterItemCount(component.Item) + HeldValue(source)) + handIns;
        return RunAction(
            Loc.Format(label, $"{Left():N0} × {ItemDisplayNames.Resolve(item)}"),
            () => new ProgressLoop(() => Environment.TickCount64, () => Left() == 0, Progress, PlanRound),
            () => Left() == 0,
            LoopOutcome,
            loop => loop.CurrentLabel);

        (List<StepAction> Actions, List<ManualStep> Manual) PlanRound()
        {
            var (step, amount) = FishBatch.Next(Left(), Held(), GameBagWorld.EmptySlots);
            if (step == FishStep.Full)
            {
                return ([], [RelicsStrings.BagsFullStopped]);
            }

            if (step == FishStep.HandIn)
            {
                handIns++;
                return ([HandInAction(exchange.Npc, exchange.Territory, exchange.Shop, slot, sources, () => Held() == 0)], []);
            }

            return ([NeedsBagSpace(collect(amount))], []);
        }
    }

    private static bool GathersWithPreviousTool(RelicLine line, string stepName) =>
        ToolLines.TryGetValue(line.CollectType, out var tool) && tool.EquipToGatherFrom is { } from
        && line.Steps.IndexOf(stepName) is var tier and > 0 && tier >= line.Steps.IndexOf(from);

    private static StepAction HandInAction(uint npcId, uint territory, uint shop, int tab, IReadOnlyList<HandInSource> sources, Func<bool> done)
    {
        var shopName = SheetText<Lumina.Excel.Sheets.CollectablesShop>(shop, row => row.Name);
        return RunAction(
            RelicsStrings.RunnerHandInCollectables,
            () =>
            {
                var npc = new GameTradeWorld(npcId, territory);
                return new CollectableHandIn(new GameCollectablesWorld(npc), MappingTheRealmIpc.TripClock,
                    () => new TalkTrade(npc, MappingTheRealmIpc.TripClock, entry => string.Equals(entry, shopName, StringComparison.OrdinalIgnoreCase),
                        string.Empty, null, () => new GameCollectablesWorld(npc).ShopOpen, menuHandler: shop),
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
            () => new TradeExchange(new GameTradeWorld(trade.Npc, trade.Territory), MappingTheRealmIpc.TripClock,
                entry => string.Equals(entry, shopName, StringComparison.OrdinalIgnoreCase), trade.Item, Received, Wanted, IsHarmlessTradeQuestion, trade.Shop),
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
