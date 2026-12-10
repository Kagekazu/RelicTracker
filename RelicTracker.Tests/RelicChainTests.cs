using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class RelicChainTests
{
    [Fact]
    public void FirstRunStartsTheNextStage() =>
        Assert.Equal(ChainMove.Stage, RelicChain.Next(2, 8, null, false, false));

    [Fact]
    public void AStageThatAdvancedMovesOn() =>
        Assert.Equal(ChainMove.Stage, RelicChain.Next(3, 8, 2, false, false));

    [Fact]
    public void AStageThatDidNotAdvancePreparesTheRestOnce()
    {
        Assert.Equal(ChainMove.Prepare, RelicChain.Next(2, 8, 2, false, false));
        Assert.Equal(ChainMove.Blocked, RelicChain.Next(2, 8, 2, false, true));
    }

    [Fact]
    public void AFailureEndsTheRunEvenMidChain() =>
        Assert.Equal(ChainMove.Failed, RelicChain.Next(3, 8, 2, true, false));

    [Fact]
    public void TheLastStageFinishes() =>
        Assert.Equal(ChainMove.Finished, RelicChain.Next(8, 8, 7, false, false));
}
