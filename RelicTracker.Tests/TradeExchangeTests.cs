using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class TradeExchangeTests
{
    private const uint Tool = 8443;
    private long now;

    private sealed class FakeWorld : ITradeWorld
    {
        public bool AtNpc;
        public bool Travelling { get; set; }
        public string? TravelError { get; set; }
        public bool MenuOpen { get; set; }
        public IReadOnlyList<string>? ListEntries => MenuOpen ? [HasMenuEntry ? "Supra Tools (DoH)" : "Small Talk"] : null;
        public bool ShopOpen { get; set; }
        public uint? DialogItem { get; set; }
        public string? QuestionText { get; set; }
        public bool HasMenuEntry = true;
        public bool HasRow = true;
        public uint RowGives = Tool;
        public bool HandInAvailable = true;
        public int Interacts, MenuPicks, RowPicks, Confirms, Cancels, Takes, Releases, Closes, Stops;

        public string? StartTravel()
        {
            Travelling = !AtNpc;
            return null;
        }

        public bool Interact()
        {
            Interacts++;
            MenuOpen = true;
            return true;
        }

        public bool SelectListEntry(int index)
        {
            MenuPicks++;
            MenuOpen = false;
            ShopOpen = Greetings == 0;
            return true;
        }

        public int LastAmount, Exchanged;
        public bool ConfirmedElsewhere;

        public bool SelectRow(uint item, int amount)
        {
            RowPicks++;
            LastAmount = amount;
            if (!HasRow)
            {
                return false;
            }

            if (ConfirmedElsewhere)
            {
                Exchanged += amount;
                return true;
            }

            DialogItem = RowGives;
            return true;
        }

        public void ConfirmDialog()
        {
            Confirms++;
            DialogItem = null;
        }

        public void CancelDialog()
        {
            Cancels++;
            DialogItem = null;
        }

        public bool TakeHandIn()
        {
            Takes++;
            return HandInAvailable;
        }

        public void ReleaseHandIn() => Releases++;
        public int IgnoredCloses;

        public void CloseShop()
        {
            Closes++;
            ShopOpen = Closes <= IgnoredCloses;
        }

        public string? UpgradeFrom => null;
        public int Greetings, Skips;
        public bool Talking => Greetings > 0 && !MenuOpen && Interacts > 0;

        public void SkipTalk()
        {
            Skips++;
            ShopOpen = --Greetings == 0;
        }

        public void ConfirmUpgrade() { }
        public void StopTravel() => Stops++;
        public int Answers;

        public void AnswerYesNo(bool yes)
        {
            Answers++;
            QuestionText = null;
        }
    }

    private TradeExchange Trade(FakeWorld world, Func<bool> received, Func<int>? amount = null) =>
        new(world, () => now, entry => entry == "Supra Tools (DoH)", Tool, received, amount);

    private void Run(TradeExchange trade, long ms)
    {
        for (long end = now + ms; now < end && !trade.Finished; now += 100)
        {
            trade.Update();
        }
    }

    [Fact]
    public void ClicksThroughTheGreetingBeforeTheShop()
    {
        var world = new FakeWorld { AtNpc = true, Greetings = 2 };
        var trade = Trade(world, () => world.Confirms > 0);
        trade.Start();

        Run(trade, 10_000);

        Assert.Equal((TradeFailure.None, 2, 1, 1), (trade.Failure, world.Skips, world.Interacts, world.MenuPicks));
        Assert.True(trade.Finished);
    }

    [Fact]
    public void ExchangeConfirmedByAnotherPluginIsNotPaidTwice()
    {
        var world = new FakeWorld { AtNpc = true, ConfirmedElsewhere = true };
        var trade = Trade(world, () => world.Exchanged > 0);
        trade.Start();

        Run(trade, 20_000);

        Assert.True(trade.Finished);
        Assert.Equal((TradeFailure.None, 1, 1, 1), (trade.Failure, world.RowPicks, world.Takes, world.Releases));
        Assert.Equal(1, world.Closes);
    }

    [Fact]
    public void RepeatedExchangeConfirmedByAnotherPluginStopsAtTheAmount()
    {
        var world = new FakeWorld { AtNpc = true, ConfirmedElsewhere = true };
        var trade = Trade(world, () => world.Exchanged >= 250, () => 250 - world.Exchanged);
        trade.Start();

        Run(trade, 20_000);

        Assert.Equal((TradeFailure.None, 3, 250), (trade.Failure, world.RowPicks, world.Exchanged));
        Assert.Equal(world.Takes, world.Releases);
    }

    [Fact]
    public void DialogConfirmedElsewhereAfterWeSawItStillCounts()
    {
        var world = new FakeWorld { AtNpc = true };
        var trade = Trade(world, () => world.Exchanged > 0);
        trade.Start();
        while (world.DialogItem is null)
        {
            Run(trade, 100);
        }

        trade.Update();
        (world.DialogItem, world.Exchanged) = (null, 1);
        Run(trade, 1_000);

        Assert.True(trade.Finished);
        Assert.Equal((TradeFailure.None, 1), (trade.Failure, world.RowPicks));
    }

    [Fact]
    public void QuestionAfterAnotherPluginConfirmedStillStops()
    {
        var world = new FakeWorld { AtNpc = true, ConfirmedElsewhere = true };
        var trade = Trade(world, () => false);
        trade.Start();
        Run(trade, 500);

        world.QuestionText = "Exchange anyway?";
        Run(trade, 500);

        Assert.Equal((TradeFailure.Question, 1, 1), (trade.Failure, world.RowPicks, world.Releases));
    }

    [Fact]
    public void WaitsUntilTheShopIsReallyClosed()
    {
        var world = new FakeWorld { AtNpc = true, ConfirmedElsewhere = true, IgnoredCloses = 1 };
        var trade = Trade(world, () => world.Exchanged > 0);
        trade.Start();

        while (world.Closes == 0)
        {
            Run(trade, 100);
        }

        Run(trade, 1_000);
        Assert.False(trade.Finished);

        Run(trade, 5_000);
        Assert.True(trade.Finished);
        Assert.Equal((TradeFailure.None, 2, false), (trade.Failure, world.Closes, world.ShopOpen));
    }

    [Fact]
    public void WalksTalksPicksAndHandsIn()
    {
        var world = new FakeWorld();
        var received = false;
        var trade = Trade(world, () => received);
        trade.Start();

        Run(trade, 1_000);
        Assert.True(world.Travelling);
        world.Travelling = false;
        Run(trade, 2_000);
        Assert.Equal(1, world.Confirms);
        Assert.Equal(1, world.Takes);

        received = true;
        Run(trade, 1_000);
        Assert.True(trade.Finished);
        Assert.Equal(TradeFailure.None, trade.Failure);
        Assert.Equal(1, world.Releases);
        Assert.Equal(1, world.Closes);
        Assert.Equal(1, world.MenuPicks);
        Assert.Equal(1, world.RowPicks);
    }

    [Fact]
    public void TalksOnceTheRouteEnds()
    {
        var world = new FakeWorld();
        var trade = Trade(world, () => false);
        trade.Start();

        Run(trade, 500);
        world.Travelling = false;
        Run(trade, 1_000);
        Assert.False(trade.Finished);
        Assert.True(world.Interacts > 0);
    }

    [Fact]
    public void ARouteErrorStillFailsTheTrip()
    {
        var world = new FakeWorld();
        var trade = Trade(world, () => false);
        trade.Start();

        Run(trade, 500);
        world.Travelling = false;
        world.TravelError = "no route";
        Run(trade, 500);
        Assert.Equal(TradeFailure.Travel, trade.Failure);
        Assert.Equal(0, world.Interacts);
    }

    [Fact]
    public void RepeatsTheExchangeWhileEachOneMakesProgress()
    {
        var world = new FakeWorld { AtNpc = true };
        var wanted = 250;
        var held = 0;
        var trade = Trade(world, () => held >= 250, () => wanted - held);
        trade.Start();

        Run(trade, 2_000);
        Assert.Equal(99, world.LastAmount);
        held = 99;
        Run(trade, 5_000);
        Assert.Equal(2, world.RowPicks);
        Assert.Equal(99, world.LastAmount);
        held = 198;
        Run(trade, 5_000);
        Assert.Equal(3, world.RowPicks);
        Assert.Equal(52, world.LastAmount);
        held = 250;
        Run(trade, 1_000);
        Assert.True(trade.Finished);
        Assert.Equal(TradeFailure.None, trade.Failure);
        Assert.Equal(3, world.Takes);
        Assert.Equal(3, world.Releases);
    }

    [Fact]
    public void StopsQuietlyWhenNoMoreCanBeAfforded()
    {
        var world = new FakeWorld { AtNpc = true };
        var affordable = 3;
        var trade = Trade(world, () => false, () => affordable);
        trade.Start();

        Run(trade, 2_000);
        Assert.Equal(3, world.LastAmount);
        affordable = 0;
        Run(trade, 1_000);
        Assert.True(trade.Finished);
        Assert.Equal(TradeFailure.None, trade.Failure);
        Assert.Equal(1, world.Closes);
    }

    [Fact]
    public void WrongItemInTheDialogIsCancelledNeverConfirmed()
    {
        var world = new FakeWorld { AtNpc = true, RowGives = 9999 };
        var trade = Trade(world, () => false);
        trade.Start();

        Run(trade, 5_000);

        Assert.Equal(TradeFailure.WrongItem, trade.Failure);
        Assert.Equal(0, world.Confirms);
        Assert.Equal(1, world.Cancels);
        Assert.Equal((1, 1), (world.Takes, world.Releases));
    }

    [Fact]
    public void AGameQuestionDuringTheHandInStopsAndHandsTextAdvanceBack()
    {
        var world = new FakeWorld { AtNpc = true };
        var trade = Trade(world, () => false);
        trade.Start();
        Run(trade, 1_000);
        Assert.Equal(1, world.Confirms);

        world.QuestionText = "Exchange anyway?";
        Run(trade, 500);

        Assert.Equal(TradeFailure.Question, trade.Failure);
        Assert.Equal("Exchange anyway?", trade.Detail);
        Assert.Equal(1, world.Releases);
    }

    [Fact]
    public void MissingMenuEntryStopsBeforeTheShop()
    {
        var world = new FakeWorld { AtNpc = true, HasMenuEntry = false };
        var trade = Trade(world, () => false);
        trade.Start();

        Run(trade, 5_000);

        Assert.Equal(TradeFailure.NoMenuEntry, trade.Failure);
        Assert.Equal(0, world.RowPicks);
    }

    [Fact]
    public void ShopOpeningWithoutAMenuIsFine()
    {
        var world = new FakeWorld { AtNpc = true, ShopOpen = true };
        var received = false;
        var trade = Trade(world, () => received);
        trade.Start();

        Run(trade, 1_000);
        received = true;
        Run(trade, 500);

        Assert.Equal(TradeFailure.None, trade.Failure);
        Assert.Equal(0, world.MenuPicks);
    }

    [Fact]
    public void NoHandInHelperStopsBeforeTheExchange()
    {
        var world = new FakeWorld { AtNpc = true, HandInAvailable = false };
        var trade = Trade(world, () => false);
        trade.Start();

        Run(trade, 20_000);

        Assert.Equal(TradeFailure.NoHandIn, trade.Failure);
        Assert.Equal((0, 0), (world.Confirms, world.RowPicks));
    }

    [Theory]
    [InlineData("You cannot currently equip this item.", TradeFailure.None, 1)]
    [InlineData("The materia will be lost.", TradeFailure.Question, 0)]
    public void OnlyAHarmlessQuestionIsAnswered(string question, TradeFailure failure, int answers)
    {
        var world = new FakeWorld { AtNpc = true };
        var done = false;
        var trade = new TradeExchange(world, () => now, entry => entry == "Supra Tools (DoH)", Tool, () => done,
            isHarmless: shown => shown.StartsWith("You cannot", StringComparison.Ordinal));
        trade.Start();
        while (world.Confirms == 0)
        {
            Run(trade, 100);
        }

        world.QuestionText = question;
        Run(trade, 1_000);
        Assert.Equal((failure, answers), (trade.Failure, world.Answers));

        done = true;
        Run(trade, 1_000);
        Assert.True(trade.Finished);
    }

    [Fact]
    public void HandInThatNeverCompletesTimesOut()
    {
        var world = new FakeWorld { AtNpc = true };
        var trade = Trade(world, () => false);
        trade.Start();

        Run(trade, 40_000);

        Assert.Equal(TradeFailure.HandInTimedOut, trade.Failure);
        Assert.Equal(1, world.Releases);
    }
}
