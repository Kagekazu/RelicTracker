using RelicTracker.IPC;

namespace RelicTracker.Runner.Retainers;

internal static class OtherStorage
{
    public static (uint Saddlebag, IReadOnlyList<(string Retainer, uint Amount)> Market) Find(IEnumerable<StoredItem> stored, uint missing)
    {
        uint Take(uint quantity)
        {
            var taken = Math.Min(missing, quantity);
            missing -= taken;
            return taken;
        }

        StoredItem[] items = [.. stored];
        var saddlebag = Take((uint)items.Where(item => item.ContainerType is "Saddlebag" or "PremiumSaddlebag").Sum(item => item.Quantity));
        return (saddlebag,
        [
            .. items.Where(item => item.ContainerType == "RetainerMarket")
                .GroupBy(item => (item.RetainerId, item.RetainerName))
                .Select(group => (group.Key.RetainerName, Amount: Take((uint)group.Sum(item => item.Quantity))))
                .Where(entry => entry.Amount > 0),
        ]);
    }
}
