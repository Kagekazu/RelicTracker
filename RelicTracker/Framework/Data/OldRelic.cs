using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace RelicTracker.Framework;

public static class OldRelic
{
    // The equipment a shop or quest takes together with `old`: itself and a Paladin's shield. Empty when the sheets don't say.
    public static uint[] Taken(ExcelModule excel, uint old, uint shop, uint quest)
    {
        IEnumerable<uint[]> costs = [];
        if (shop != 0)
        {
            costs = excel.GetSheet<SpecialShop>().GetRow(shop).Item.Select(entry => entry.ItemCosts.Select(cost => cost.ItemCost.RowId).ToArray());
        }
        else if (quest != 0)
        {
            var reward = excel.GetSheet<Quest>().GetRow(quest + 65536u).Reward[0].RowId;
            costs = excel.GetSubrowSheet<QuestClassJobReward>().GetRowOrDefault(reward)?.Select(entry => entry.RequiredItem.Select(item => item.RowId).ToArray()) ?? [];
        }

        var items = excel.GetSheet<Item>();
        return [.. (costs.FirstOrDefault(taken => taken.Contains(old)) ?? []).Where(id => items.GetRowOrDefault(id)?.EquipSlotCategory.RowId > 0)];
    }

    // The armoire only reports its contents once it was opened, so "not seen in storage" doesn't mean it isn't there.
    public static uint[] Missing(IEnumerable<uint> taken, bool mustHave, Func<uint, bool> onCharacter, Func<uint, bool> seenInStorage) =>
        [.. taken.Where(id => id != 0 && !onCharacter(id) && (mustHave || seenInStorage(id))).Distinct()];

    public static (uint[] Stored, uint[] Buy, uint[] Gone) Sort(IEnumerable<uint> missing, Func<uint, bool> seenInStorage, Func<uint, bool> canBuy)
    {
        var all = missing.ToLookup(seenInStorage);
        var unseen = all[false].ToLookup(canBuy);
        return ([.. all[true]], [.. unseen[true]], [.. unseen[false]]);
    }

    public static uint ZodiacShield(ExcelModule excel, uint sword) =>
        excel.GetSheet<RelicItem>().Where(row => row.GladiatorItem.RowId == sword).Select(row => row.ShieldItem.RowId).FirstOrDefault();
}
