using RelicTracker.Framework;
using Xunit;

namespace RelicTracker.Tests;

public class NodeTimesTests
{
    private static readonly (int, int)[] Morning = [(NodeTimes.Minutes(600), NodeTimes.Minutes(300))];
    private static readonly (int, int)[] AlwaysUp = [];
    private static readonly (int, int)[] TwiceADay = [(NodeTimes.Minutes(1000), NodeTimes.Minutes(160)), (NodeTimes.Minutes(2200), NodeTimes.Minutes(160))];

    [Fact]
    public void AlwaysUpNodeHasNoTimer() =>
        Assert.Null(NodeTimes.UntilOpen([], 0));

    [Theory]
    [InlineData(5 * 60, 175)]
    [InlineData(6 * 60, 0)]
    [InlineData(8 * 60 + 59, 0)]
    [InlineData(9 * 60, 21 * 175)]
    public void WaitsInRealTimeForTheNextWindow(int eorzeaMinutes, int seconds) =>
        Assert.Equal(seconds, NodeTimes.UntilOpen(Morning, eorzeaMinutes)!.Value.TotalSeconds, 3);

    [Theory]
    [InlineData(11 * 60 + 59, 0)]
    [InlineData(12 * 60, 10 * 175)]
    [InlineData(23 * 60 + 59, 0)]
    [InlineData(24 * 60, 10 * 175)]
    public void PicksTheSoonestWindow(int eorzeaMinutes, int seconds) =>
        Assert.Equal(seconds, NodeTimes.UntilOpen(TwiceADay, eorzeaMinutes)!.Value.TotalSeconds, 3);

    [Fact]
    public void WindowPastMidnightIsStillOpen() =>
        Assert.Equal(TimeSpan.Zero, NodeTimes.UntilOpen([(23 * 60, 120)], 30));

    [Fact]
    public void OnlyTimedNodesAndAetherialReductionNeedTheHomeWorld()
    {
        Assert.False(NodeTimes.NeedsHomeWorld([AlwaysUp, AlwaysUp]));
        Assert.True(NodeTimes.NeedsHomeWorld([Morning]));
        Assert.True(NodeTimes.NeedsHomeWorld([AlwaysUp, Morning]));
        Assert.True(NodeTimes.NeedsHomeWorld([]));
    }
}
