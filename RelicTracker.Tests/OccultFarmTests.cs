using RelicTracker.Runner;
using RelicTracker.Runner.Occult;
using Xunit;

namespace RelicTracker.Tests;

public class OccultFarmTests
{
    private bool have;
    private const uint Village = 1278;
    private const uint SouthHorn = 1252;
    private const string Horn = "the Occult Crescent: South Horn";
    private long now;

    private sealed class FakeWorld : IOccultWorld
    {
        public uint Territory { get; set; } = Village;
        public bool QuestAccepted { get; set; } = true;
        public bool QuestRunning { get; set; }
        public int QuestStarts;
        public int QuestStops;
        public bool Queued { get; set; }
        public bool PopShown { get; set; }
        public int QueueLeaves;
        public void LeaveQueue()
        {
            QueueLeaves++;
            Queued = false;
        }

        public int Commences;
        public bool FarmReady { get; set; } = true;
        public bool Farming { get; set; }
        public int FarmStops;

        public string? StartQuest()
        {
            QuestStarts++;
            QuestRunning = true;
            return null;
        }

        public void StopQuest()
        {
            QuestStops++;
            QuestRunning = false;
        }

        public void Commence()
        {
            Commences++;
            PopShown = false;
        }

        public string? StartFarm()
        {
            Farming = true;
            return null;
        }

        public void StopFarm()
        {
            FarmStops++;
            Farming = false;
        }
    }

    private sealed class FakeJeffroy(FakeWorld world) : ITradeWorld
    {
        public bool Travelling => false;
        public string? TravelError => null;
        public bool ShopOpen => false;
        public uint? DialogItem => null;
        public string? QuestionText => null;
        public IReadOnlyList<string>? ListEntries { get; private set; }
        public List<string> Picked = [];
        public bool NoHornEntry;

        public string? StartTravel() => null;

        public bool Interact()
        {
            ListEntries = NoHornEntry ? ["Nothing."] : [$"Journey to {Horn}.", "Nothing."];
            return true;
        }

        public bool SelectListEntry(int index)
        {
            Picked.Add(ListEntries![index]);
            if (ListEntries[index].StartsWith("Journey", StringComparison.Ordinal))
            {
                ListEntries = ["Yes.", "No."];
            }
            else
            {
                ListEntries = null;
                world.Queued = true;
            }

            return true;
        }

        public bool SelectRow(uint item, int amount) => false;
        public void ConfirmDialog() { }
        public void CancelDialog() { }
        public void CloseShop() { }
        public uint UpgradeFrom { get; set; }
        public bool Talking => false;
        public void SkipTalk() { }
        public void ConfirmUpgrade()
        {
            UpgradeFrom = 0;
        }
        public void StopTravel() { }
        public void AnswerYesNo(bool yes) { }
    }

    private (OccultFarm Farm, FakeWorld World, FakeJeffroy Jeffroy) Create(Func<bool>? done = null)
    {
        var world = new FakeWorld();
        var jeffroy = new FakeJeffroy(world);
        var farm = new OccultFarm(world, () => now, SouthHorn,
            () => new TalkTrade(jeffroy, () => now, entry => entry.Contains(Horn, StringComparison.OrdinalIgnoreCase), "Yes.", null,
                () => world.Queued || world.PopShown || world.Territory == SouthHorn),
            done ?? (() => false));
        farm.Start();
        return (farm, world, jeffroy);
    }

    private void Run(OccultFarm farm, int frames = 20, long stepMs = 4_000)
    {
        for (var i = 0; i < frames && !farm.Finished; i++)
        {
            now += stepMs;
            farm.Update();
        }
    }

    [Fact]
    public void QueuesAtJeffroyCommencesAndStartsBocchi()
    {
        var (farm, world, jeffroy) = Create();
        Run(farm, 10);
        Assert.Equal([$"Journey to {Horn}.", "Yes."], jeffroy.Picked);
        Assert.True(world.Queued);

        world.Queued = false;
        world.PopShown = true;
        Run(farm, 2);
        Assert.Equal(1, world.Commences);

        world.Territory = SouthHorn;
        Run(farm, 3);
        Assert.True(world.Farming);
        Assert.False(farm.Finished);
    }

    [Fact]
    public void StoppingInTheQueueLeavesIt()
    {
        var (farm, world, _) = Create();
        Run(farm, 10);
        Assert.True(world.Queued);

        farm.Abort();
        Assert.Equal((1, false), (world.QueueLeaves, world.Queued));
    }

    [Fact]
    public void AcceptsTheQuestFirstAndStopsQuestionableOnceAccepted()
    {
        var (farm, world, _) = Create();
        world.QuestAccepted = false;
        Run(farm, 2);
        Assert.Equal(1, world.QuestStarts);

        world.QuestAccepted = true;
        Run(farm, 1);
        Assert.Equal(1, world.QuestStops);
    }

    [Fact]
    public void AlreadyInTheHornSkipsStraightToFarming()
    {
        var (farm, world, jeffroy) = Create();
        world.Territory = SouthHorn;
        Run(farm, 3);
        Assert.Empty(jeffroy.Picked);
        Assert.True(world.Farming);
    }

    [Fact]
    public void StopsBocchiOnceTheDropsAreIn()
    {
        var (farm, world, _) = Create(() => have);
        world.Territory = SouthHorn;
        Run(farm, 3);
        have = true;
        Run(farm, 2);
        Assert.True(farm.Finished);
        Assert.Equal(OccultFailure.None, farm.Failure);
        Assert.Equal(1, world.FarmStops);
    }

    [Fact]
    public void QueuesBackInAfterBeingDroppedOutOfTheHorn()
    {
        var (farm, world, jeffroy) = Create();
        world.Territory = SouthHorn;
        Run(farm, 3);
        Assert.True(world.Farming);

        world.Territory = Village;
        Run(farm, 8);
        Assert.False(farm.Finished);
        Assert.Equal(1, world.FarmStops);
        Assert.Equal([$"Journey to {Horn}.", "Yes."], jeffroy.Picked);
    }

    [Fact]
    public void KeepsGoingBackInAsLongAsAVisitBroughtSomethingIn()
    {
        var worth = 0;
        var world = new FakeWorld { Territory = SouthHorn };
        var jeffroy = new FakeJeffroy(world);
        var farm = new OccultFarm(world, () => now, SouthHorn,
            () => new TalkTrade(jeffroy, () => now, entry => entry.Contains(Horn, StringComparison.OrdinalIgnoreCase), "Yes.", null, () => world.Queued),
            () => false, new OccultVisits(() => worth));
        farm.Start();
        for (var visit = 0; visit < 6; visit++)
        {
            Run(farm, 3);
            Assert.True(world.Farming);
            worth += 100;
            world.Territory = Village;
            Run(farm, 8);
            Assert.False(farm.Finished);
            world.Queued = false;
            world.Territory = SouthHorn;
        }

        Run(farm, 3);
        world.Territory = Village;
        Run(farm, 2);
        Assert.Equal((true, OccultFailure.NoGain), (farm.Finished, farm.Failure));
    }

    [Fact]
    public void GainsFromBeforeAShoppingTripCountForTheSameVisit()
    {
        var worth = 0;
        var visits = new OccultVisits(() => worth);
        visits.Begin();
        worth = 500;
        visits.Begin();
        Assert.True(visits.EndedWithGain());
        visits.Begin();
        Assert.False(visits.EndedWithGain());
    }

    [Fact]
    public void BocchiStoppingEarlyFailsTheFarm()
    {
        var (farm, world, _) = Create();
        world.Territory = SouthHorn;
        Run(farm, 3);
        world.Farming = false;
        Run(farm, 6);
        Assert.True(farm.Finished);
        Assert.Equal(OccultFailure.Farm, farm.Failure);
    }

    [Fact]
    public void GivesUpAfterThreeFailedTalks()
    {
        var (farm, world, jeffroy) = Create();
        jeffroy.NoHornEntry = true;
        Run(farm, 60);
        Assert.True(farm.Finished);
        Assert.Equal(OccultFailure.Entry, farm.Failure);
        Assert.False(world.Farming);
    }

    [Fact]
    public void NeverTakesOverAQueueItDidntStart()
    {
        var world = new FakeWorld { Queued = true };
        var farm = new OccultFarm(world, () => now, SouthHorn, () => throw new InvalidOperationException("no talk expected"), () => false);
        farm.Start();
        Run(farm, 2);
        Assert.True(farm.Finished);
        Assert.Equal(OccultFailure.OtherQueue, farm.Failure);
        Assert.Equal(0, world.Commences);
    }
}
