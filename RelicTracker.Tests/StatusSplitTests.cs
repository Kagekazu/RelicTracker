using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class StatusSplitTests
{
    [Fact]
    public void BookStatusSplitsIntoGroupsAndCurrentAction()
    {
        var status = StatusSplit.Of("Book of Skyfire I \u00b7 Books finished: 0/9\n\u00bb Dungeons 2/3\n    \u2713 the Stone Vigil\n    \u00b7 the Lost City of Amdapor\n\u00bb Leves 0/3\n\u2192 Hunt basilisk (3 left)\n0:12 flying");

        Assert.Equal(["Book of Skyfire I \u00b7 Books finished: 0/9"], status.Intro);
        Assert.Equal(["Dungeons 2/3", "Leves 0/3"], status.Groups.Select(group => group.Title));
        Assert.Equal(2f / 3f, status.Groups[0].Fraction, 3);
        Assert.Equal(["\u2713 the Stone Vigil", "\u00b7 the Lost City of Amdapor"], status.Groups[0].Targets);
        Assert.Equal("Hunt basilisk (3 left)", status.Now);
        Assert.Equal(["0:12 flying"], status.Detail);
    }

    [Fact]
    public void PlainStatusStaysPlain()
    {
        var status = StatusSplit.Of("12 / 30 gathered\nnext node in 2:10");

        Assert.Equal(["12 / 30 gathered", "next node in 2:10"], status.Intro);
        Assert.Empty(status.Groups);
        Assert.Null(status.Now);
    }

    [Fact]
    public void HeadingWithoutCountHasNoProgress() => Assert.Equal(0f, StatusSplit.Of("\u00bb Dungeons").Groups[0].Fraction);
}
