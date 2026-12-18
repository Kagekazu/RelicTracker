using RelicTracker.Framework;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private HashSet<uint>? wantedMaterials;

    private BagCleanup JunkCleanup => field ??= new(
        new GameBagWorld(item => (wantedMaterials ??= WantedMaterials()).Contains(item)),
        () => Environment.TickCount64,
        () => config.DiscardJunk,
        gone => BagMessage(Loc.Format(RelicsStrings.BagsDiscarded, string.Join(", ", gone.Select(entry => $"{entry.Count:N0} × {ItemDisplayNames.Resolve(entry.Item)}")))),
        free => BagMessage(Loc.Format(config.DiscardJunk ? RelicsStrings.BagsLow : RelicsStrings.BagsLowTurnOn, free)),
        RunnerLog);

    private static void BagMessage(string text) => Svc.Chat.Print(text, "Reliquary");

    private HashSet<uint> WantedMaterials()
    {
        var exchanges = catalog.Exchanges.Values.SelectMany(exchange => exchange.Steps.Values).SelectMany(step => step.Slots).ToList();
        HashSet<uint> wanted =
        [
            .. data.Expansions.Values.SelectMany(sheet => sheet.Materials).SelectMany(row => row.MaterialIds),
            .. (catalog.Resplendent?.Slots ?? []).SelectMany(slot => slot.Tiers).SelectMany(tier => new[] { tier.Material, tier.Component }),
            .. exchanges.SelectMany(slot => slot.ItemExchanges).SelectMany(trade => new[] { trade.Item, trade.CostItem }),
            .. exchanges.SelectMany(slot => slot.Gathered).Select(gathered => gathered.Item),
            .. exchanges.SelectMany(slot => slot.Components).SelectMany(component => component.Sources.Select(source => source.Collectable).Append(component.Item)),
            .. catalog.Lines.SelectMany(line => line.RelicIds),
            .. catalog.Farming?.Items.Keys.AsEnumerable() ?? [],
            .. catalog.Farming?.Occult.Keys.AsEnumerable() ?? [],
            .. catalog.Tomestones?.Prices.Keys.AsEnumerable() ?? [],
        ];
        Queue<uint> open = new(wanted);
        while (open.TryDequeue(out var item))
        {
            foreach (var (ingredient, _) in CraftRecipes(item).SelectMany(recipe => recipe.Ingredients))
            {
                if (ingredient != 0 && wanted.Add(ingredient))
                {
                    open.Enqueue(ingredient);
                }
            }
        }

        return wanted;
    }

    private string? BagsFull() => JunkCleanup.Full ? RelicsStrings.BagsFullStopped : null;

    private StepAction StartsWithBagSpace(StepAction action) => action with { Start = () => BagsFull() ?? action.Start() };

    private StepAction NeedsBagSpace(StepAction action) => StartsWithBagSpace(action) with
    {
        IsBusy = () => (!JunkCleanup.Full || Svc.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat]) && action.IsBusy(),
        WhyUnfinished = () => BagsFull() ?? action.WhyUnfinished?.Invoke(),
    };
}
