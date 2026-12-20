using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class QuestRouteTests
{
    // Pugilist's quests: 178 > 532 > 553 for characters who started as one, 533 for the others; 555 and 698 split the same way.
    private static readonly Dictionary<uint, (uint[] Before, bool AnyOne)> Pugilist = new()
    {
        [178] = ([], false),
        [532] = ([178], false),
        [553] = ([532], false),
        [533] = ([], false),
        [554] = ([553, 533], true),
        [555] = ([554, 533], false),
        [698] = ([554, 553], false),
        [558] = ([555, 698], true),
        [705] = ([], false),
        [1121] = ([558, 705], false),
    };

    private static readonly uint[] Prerequisites = [178, 532, 553, 533, 554, 555, 698, 558, 705];

    private static List<uint> Needed(uint[] done, params uint[] canStart) =>
        QuestRoute.StillNeeded(Prerequisites, [1121], quest => Pugilist[quest], done.Contains, canStart.Contains);

    [Fact]
    public void TheOtherRouteIsNeverAskedFor()
    {
        Assert.Empty(Needed([533, 554, 555, 558, 705]));
        Assert.Empty(Needed([178, 532, 553, 554, 698, 558, 705]));
        Assert.Equal([705u], Needed([533, 554, 555, 558]));
    }

    [Fact]
    public void AHalfDoneChainStaysOnItsOwnRoute()
    {
        Assert.Equal([555u, 558u], Needed([533, 554, 705], 555));
        Assert.Equal([698u, 558u], Needed([178, 532, 553, 554, 705], 698));
    }

    [Fact]
    public void ANewCharacterGetsTheRouteThatCanBeStarted()
    {
        Assert.Equal([533u, 554u, 555u, 558u], Needed([705], 533));
        Assert.Equal([178u, 532u, 553u, 554u, 698u, 558u], Needed([705], 178));
    }

    [Fact]
    public void QuestsWithoutALinkStillCount() =>
        Assert.Equal([9u], QuestRoute.StillNeeded([9], [], _ => ([], false), _ => false, _ => false));
}
