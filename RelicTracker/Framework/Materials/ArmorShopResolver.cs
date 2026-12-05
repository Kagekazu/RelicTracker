using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace RelicTracker.Framework;

public static class ArmorShopResolver
{
    public static void Apply(RelicDataService data, RelicCatalog catalog)
    {
        try
        {
            var notes = BundledData.ReadJson<Dictionary<string, Dictionary<string, string>>>("armor_notes.json") ?? [];
            var prices = ShopPrices(GameSheets.English<SpecialShop>());
            foreach (var line in catalog.ArmorLines)
            {
                data.ArmorCosts[line.Expansion] = BuildCosts(line, id => prices[id], notes);
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[RelicTracker] Could not read armor prices from SpecialShop.");
        }
    }

    public static List<ArmorCostRow> BuildCosts(
        ArmorLine line,
        Func<uint, IEnumerable<(uint Id, string Name, uint Amount)>> prices,
        Dictionary<string, Dictionary<string, string>> notes)
    {
        List<ArmorCostRow> costs = [];
        foreach (var tier in line.AllTiers)
        {
            for (var slot = 0; slot < ArmorCostCalculator.PiecesPerSet; slot++)
            {
                var materials = prices(tier.PieceIds[slot]);
                if (tier.CollectType == "Augmented Law's Order")
                {
                    // Show the plating players farm, not the token it is traded for.
                    materials = materials.SelectMany(token => prices(token.Id));
                }

                foreach (var (id, name, amount) in materials)
                {
                    var row = costs.Find(cost => cost.CollectType == tier.CollectType && cost.CurrencyId == id);
                    if (row is null)
                    {
                        row = new()
                        {
                            CollectType = tier.CollectType,
                            CurrencyId = id,
                            Currency = name,
                            Sets = tier.Pieces / ArmorCostCalculator.PiecesPerSet,
                            Note = notes.GetValueOrDefault(tier.CollectType)?.GetValueOrDefault(name),
                        };
                        costs.Add(row);
                    }

                    row.SlotPrices[slot] = amount;
                }
            }
        }

        return costs;
    }

    public static ILookup<uint, (uint Id, string Name, uint Amount)> ShopPrices(ExcelSheet<SpecialShop> shops) =>
        (from shop in shops
         from offer in shop.Item
         where offer.ReceiveItems.Count > 0 && offer.ReceiveItems[0].Item.RowId != 0
         from cost in offer.ItemCosts
         where cost.CurrencyCost > 0 && cost.ItemCost.ValueNullable is { EquipSlotCategory.RowId: 0 }
         select (Received: offer.ReceiveItems[0].Item.RowId,
             Price: (cost.ItemCost.RowId, cost.ItemCost.Value.Name.ToString(), cost.CurrencyCost)))
        .ToLookup(entry => entry.Received, entry => entry.Price);
}
