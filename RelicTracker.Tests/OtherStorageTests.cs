using RelicTracker.IPC;
using RelicTracker.Runner.Retainers;
using Xunit;

namespace RelicTracker.Tests;

public class OtherStorageTests
{
    private static readonly StoredItem[] Stored =
    [
        new(1, false, 2, 0, "Saddlebag"),
        new(1, false, 1, 0, "PremiumSaddlebag"),
        new(1, false, 50, 7, "RetainerBag", "Alpha"),
        new(1, false, 4, 7, "RetainerMarket", "Alpha"),
        new(1, true, 1, 7, "RetainerMarket", "Alpha"),
        new(1, false, 9, 8, "RetainerMarket"),
    ];

    [Fact]
    public void TheSaddlebagIsUsedBeforeTheMarket()
    {
        var (saddlebag, market) = OtherStorage.Find(Stored, 2);
        Assert.Equal(2u, saddlebag);
        Assert.Empty(market);
    }

    [Fact]
    public void TheMarketIsSplitPerRetainer()
    {
        var (saddlebag, market) = OtherStorage.Find(Stored, 10);
        Assert.Equal(3u, saddlebag);
        Assert.Equal([("Alpha", 5u), (string.Empty, 2u)], market);
    }
}
