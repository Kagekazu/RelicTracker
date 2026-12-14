using RelicTracker.Framework;
using Xunit;

namespace RelicTracker.Tests;

public class OldRelicTests
{
    private const uint Tool = 1;
    private const uint Shield = 2;

    [Fact]
    public void ToolOnTheCharacterBlocksNothing() =>
        Assert.Empty(OldRelic.Missing([Tool], true, _ => true, _ => true));

    [Fact]
    public void ToolInAnUnopenedArmoireStillBlocks() =>
        Assert.Equal([Tool], OldRelic.Missing([Tool], true, _ => false, _ => false));

    [Fact]
    public void OnlyTheStoredShieldIsNamedOnce() =>
        Assert.Equal([Shield], OldRelic.Missing([Tool, Tool, Shield, Shield], true, id => id == Tool, _ => false));

    [Fact]
    public void AcceptedQuestBlocksOnlyWhatIsSeenInStorage()
    {
        Assert.Empty(OldRelic.Missing([Tool], false, _ => false, _ => false));
        Assert.Equal([Tool], OldRelic.Missing([Tool], false, _ => false, id => id == Tool));
    }

    [Fact]
    public void MissingRelicIsBoughtBackOnlyWhenItIsNowhere()
    {
        var (stored, buy, gone) = OldRelic.Sort([1, 2, 3], id => id == 1, id => id != 3);

        Assert.Equal([[1u], [2u], [3u]], new[] { stored, buy, gone });
    }

    [Fact]
    public void NoShieldIsNotAnItem() =>
        Assert.Empty(OldRelic.Missing([0], true, _ => false, _ => true));
}
