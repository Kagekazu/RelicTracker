using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class SandTradeTests
{
    [Theory]
    [InlineData(60, 150, 150, 30)]
    [InlineData(59, 150, 150, 30)]
    [InlineData(60, 20, 150, 4)]
    [InlineData(60, 150, 4, 0)]
    [InlineData(0, 150, 150, 0)]
    [InlineData(400, 999, 999, 99)]
    public void TradesWhatIsMissingAndCanBePaid(int missing, int ink, int mist, int trades) =>
        Assert.Equal(trades, SandTrade.Trades(missing, [(ink, 5), (mist, 5)]));

    [Fact]
    public void OnlyTheExactTradeIsPicked()
    {
        (uint, uint)[] wanted = [(7885, 5), (6268, 5)];
        Assert.Equal(1, SandTrade.Find([[(1, 5)], [(6268, 5), (7885, 5)]], wanted));
        Assert.Equal(-1, SandTrade.Find([[(7885, 5)], [(6268, 5), (7885, 1)], [(6268, 5), (7885, 5), (9, 1)]], wanted));
    }

    [Fact]
    public void RowAndAmountAreSetBeforeTrading()
    {
        Assert.Equal((SandTrade.Move.Select, 4), SandTrade.Next(4, 30, 0, 1));
        Assert.Equal((SandTrade.Move.Amount, 30), SandTrade.Next(4, 30, 4, 1));
        Assert.Equal((SandTrade.Move.Trade, 0), SandTrade.Next(4, 30, 4, 30));
    }
}
