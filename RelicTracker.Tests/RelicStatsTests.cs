using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class RelicStatsTests
{
    private static readonly uint[] Picks = [27, 44, 22];

    [Theory]
    [InlineData(new uint[] { 22, 27, 44, 45 }, new[] { 1, 2, 0 })] // melee
    [InlineData(new uint[] { 22, 27, 44, 46 }, new[] { 1, 2, 0 })] // caster
    [InlineData(new uint[] { 27, 44, 45, 19 }, new[] { 0, 1, 2 })] // tank
    [InlineData(new uint[] { 27, 44, 46, 6 }, new[] { 0, 1, 2 })] // healer
    public void EachRoleGetsThePicksItHasThenTheNextStat(uint[] options, int[] expected) =>
        Assert.Equal(expected, RelicStats.Choose(options, Picks));

    [Fact]
    public void ATankPickCountsAsPietyOnAHealer() =>
        Assert.Equal([3, 2, 0], RelicStats.Choose([27, 44, 46, 6], [19, 45, 27])!);

    [Fact]
    public void NothingIsChosenWithoutThreeDifferentKnownStats()
    {
        Assert.Null(RelicStats.Choose([], Picks));
        Assert.Null(RelicStats.Choose([27, 44, 0, 0], Picks));
        Assert.Null(RelicStats.Choose([27, 27, 44, 0], Picks));
    }

    [Fact]
    public void PickingAStatThatIsAlreadyPickedSwapsThem()
    {
        Assert.Equal([22u, 44u, 27u], RelicStats.Swap(Picks, 0, 22));
        Assert.Equal([27u, 45u, 22u], RelicStats.Swap(Picks, 1, 45));
    }
}
