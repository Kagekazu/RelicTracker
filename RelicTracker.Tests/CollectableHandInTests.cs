using RelicTracker.Runner;
using RelicTracker.Runner.Collectables;
using Xunit;

namespace RelicTracker.Tests;

public class CollectableHandInTests
{
    private const string Exchange = "Trade Goods Exchange";
    private long now;

    private sealed class FakeShop : ICollectablesWorld
    {
        public bool ShopOpen { get; set; }
        public IReadOnlyList<(uint Item, uint AgentIndex)> Rows { get; set; } = [(100, 1), (200, 2)];
        public Dictionary<uint, uint> Held = new() { [100] = 3, [200] = 2 };
        public int Components;
        public int PerCollectable = 3;
        public uint Selected;
        public int? Tab;
        public bool Stuck;
        public string? QuestionText { get; set; }
        public List<bool> Answers = [];
        public int Closes;

        public void SelectTab(int tab) => Tab = tab;
        public void SelectRow(uint agentIndex) => Selected = Rows.First(row => row.AgentIndex == agentIndex).Item;

        public void TradeBest()
        {
            if (Stuck || Held.GetValueOrDefault(Selected) == 0)
            {
                return;
            }

            Held[Selected]--;
            Components += PerCollectable;
        }

        public void AnswerYesNo(bool yes) => Answers.Add(yes);

        public void Close()
        {
            Closes++;
            ShopOpen = false;
        }
    }

    private sealed class FakeNpc(FakeShop shop) : ITradeWorld
    {
        public bool Travelling => false;
        public string? TravelError => null;
        public bool ShopOpen => false;
        public uint? DialogItem => null;
        public string? QuestionText => null;
        public IReadOnlyList<string>? ListEntries { get; private set; }
        public uint UpgradeFrom => 0;
        public bool Talking => false;
        public void SkipTalk() { }
        public int Talks;

        public string? StartTravel() => null;

        public bool Interact()
        {
            Talks++;
            ListEntries = [Exchange, "Nothing."];
            return true;
        }

        public bool SelectListEntry(int index)
        {
            ListEntries = null;
            shop.ShopOpen = true;
            return true;
        }

        public bool SelectRow(uint item, int amount) => false;
        public void ConfirmDialog() { }
        public void CancelDialog() { }
        public void CloseShop() { }
        public void StopTravel() { }
        public void AnswerYesNo(bool yes) { }
        public void ConfirmUpgrade() { }
    }

    private (CollectableHandIn HandIn, FakeShop Shop) Create(int need)
    {
        var shop = new FakeShop();
        var npc = new FakeNpc(shop);
        var handIn = new CollectableHandIn(shop, () => now,
            () => new TalkTrade(npc, () => now, entry => entry == Exchange, string.Empty, null, () => shop.ShopOpen), 3,
            [new(100, () => shop.Held[100]), new(200, () => shop.Held[200])],
            () => shop.Components >= need);
        handIn.Start();
        return (handIn, shop);
    }

    private void Run(CollectableHandIn handIn, int frames = 80)
    {
        for (var i = 0; i < frames && !handIn.Finished; i++)
        {
            now += 1_000;
            handIn.Update();
        }
    }

    [Fact]
    public void TradesUntilEnoughComponentsThenCloses()
    {
        var (handIn, shop) = Create(6);
        Run(handIn);
        Assert.True(handIn.Finished);
        Assert.Equal(HandInFailure.None, handIn.Failure);
        Assert.Equal(3, shop.Tab);
        Assert.Equal(6, shop.Components);
        Assert.Equal(1u, shop.Held[100]);
        Assert.Equal(1, shop.Closes);
    }

    [Fact]
    public void MovesToTheNextCollectableWhenOneRunsOut()
    {
        var (handIn, shop) = Create(15);
        Run(handIn);
        Assert.Equal(HandInFailure.None, handIn.Failure);
        Assert.Equal(0u, shop.Held[100]);
        Assert.Equal(0u, shop.Held[200]);
        Assert.Equal(15, shop.Components);
    }

    [Fact]
    public void ATradeThatDoesNothingStops()
    {
        var (handIn, shop) = Create(6);
        shop.Stuck = true;
        Run(handIn);
        Assert.Equal(HandInFailure.Stuck, handIn.Failure);
        Assert.False(shop.ShopOpen);
    }

    [Fact]
    public void NeverAcceptsLosingRewardsOverTheCap()
    {
        var (handIn, shop) = Create(6);
        Run(handIn, 5);
        shop.QuestionText = "You are unable to carry any more. Proceed anyway?";
        Run(handIn, 2);
        Assert.Equal(HandInFailure.Question, handIn.Failure);
        Assert.Equal([false], shop.Answers);
    }

    [Fact]
    public void NothingToTradeSkipsTheTalk()
    {
        var shop = new FakeShop { Held = new() { [100] = 0, [200] = 0 } };
        var npc = new FakeNpc(shop);
        var handIn = new CollectableHandIn(shop, () => now,
            () => new TalkTrade(npc, () => now, entry => entry == Exchange, string.Empty, null, () => shop.ShopOpen), 3,
            [new(100, () => shop.Held[100]), new(200, () => shop.Held[200])], () => false);
        handIn.Start();
        Assert.True(handIn.Finished);
        Assert.Equal(0, npc.Talks);
    }

    [Theory]
    [InlineData(140, 1)]
    [InlineData(35, 3)]
    [InlineData(20, 7)]
    public void CatchesFishInBatchesThatFitTheBags(int freeSlots, int expectedRounds)
    {
        uint caught = 0, held = 0;
        var rounds = 0;
        while (caught < 40)
        {
            var (step, amount) = FishBatch.Next(40 - caught, held, freeSlots - (int)held);
            Assert.NotEqual(FishStep.Full, step);
            Assert.True(freeSlots - held - amount >= FishBatch.SpareSlots);
            (caught, held) = step == FishStep.HandIn ? (caught, 0) : (caught + amount, held + amount);
            Assert.True(++rounds < 100);
        }

        Assert.Equal(expectedRounds, rounds);
    }

    [Fact]
    public void TradesOtherHeldCollectablesBeforeCallingTheBagsFull()
    {
        Assert.Equal((FishStep.HandIn, 0u), FishBatch.Next(40, 12, 3));
        Assert.Equal((FishStep.Full, 0u), FishBatch.Next(40, 0, FishBatch.SpareSlots + FishBatch.SmallestBatch - 1));
    }
}
