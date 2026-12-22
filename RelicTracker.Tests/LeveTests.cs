using System.Numerics;
using RelicTracker.Runner;
using RelicTracker.Runner.Leves;
using Xunit;

namespace RelicTracker.Tests;

public class LeveRunTests
{
    private long now;

    private sealed class FakeWorld : ILeveWorld
    {
        public bool Held { get; set; } = true;
        public bool Guiding { get; set; }
        public bool Complete { get; set; }
        public bool Running { get; set; }
        public bool Dead { get; set; }
        public bool InCombat { get; set; }
        public bool Mounted { get; set; }
        public bool AtStart { get; set; }
        public bool Travelling { get; set; }
        public string? TravelError { get; set; }
        public bool TravelStopped => false;
        public bool ObjectWaiting { get; set; }
        public bool ObjectInReach { get; set; }
        public bool ReturnOffered { get; set; }
        public int Initiates, Fights, Stops, Uses, Returns, StartTrips, ObjectTrips;
        public bool StartUnreachable;
        public Action? OnInitiate;

        public void Dismount() => Mounted = false;

        public string? TravelToStart()
        {
            StartTrips++;
            (AtStart, TravelError) = (!StartUnreachable, StartUnreachable ? "no route" : null);
            return null;
        }

        public void StopTravel() => (Travelling, TravelError) = (false, null);

        public void Initiate()
        {
            Initiates++;
            OnInitiate?.Invoke();
        }

        public string? StartFighting()
        {
            Fights++;
            return null;
        }

        public void KeepFighting()
        {
        }

        public bool Paused;
        public void PauseFighting(bool pause) => Paused = pause;
        public void StopFighting() => Stops++;

        public string? TravelToObject()
        {
            ObjectTrips++;
            Travelling = true;
            return null;
        }

        public void UseObject() => Uses++;

        public void AcceptReturn()
        {
            Returns++;
            Running = false;
        }

        public IReadOnlyList<Vector3> GuardSpots { get; set; } = [];
        public Vector3 PlayerPosition { get; set; }
        public bool LeveMobsNearby { get; set; }
        public List<Vector3> SpotTrips = [];
        public Vector3? Follower { get; set; }
        public Vector3? GuideGoal { get; set; }
        public int Walks, Beckons;

        public string? WalkTo(Vector3 spot)
        {
            Walks++;
            Travelling = true;
            return null;
        }

        public void Beckon() => Beckons++;

        public string? TravelToSpot(Vector3 spot)
        {
            SpotTrips.Add(spot);
            Travelling = true;
            return null;
        }
    }

    private void Run(LeveRun run, long ms, Action? each = null)
    {
        for (long end = now + ms; now < end && !run.Finished; now += 100)
        {
            each?.Invoke();
            run.Update();
        }
    }

    [Fact]
    public void ADoneLeveTakesTheRideBackBeforeItEnds()
    {
        var world = new FakeWorld();
        world.OnInitiate = () => world.Running = true;
        var run = new LeveRun(world, () => now, 3);
        run.Start();
        Run(run, 5_000);

        Assert.Equal(1, world.StartTrips);
        Assert.Equal(1, world.Initiates);
        Assert.Equal(1, world.Fights);
        Assert.False(run.Finished);

        world.Complete = true;
        Run(run, 2_000);
        Assert.False(run.Finished);
        Assert.Equal(1, world.Stops);

        world.ReturnOffered = true;
        Run(run, 2_000);
        Assert.True(run.Finished);
        Assert.Equal(LeveFailure.None, run.Failure);
        Assert.Equal(1, world.Returns);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void AFailedLeveIsStartedAgainUntilTheRetriesRunOut(int retries)
    {
        var world = new FakeWorld { AtStart = true };
        world.OnInitiate = () => world.Running = true;
        var run = new LeveRun(world, () => now, retries);
        run.Start();
        Run(run, 60_000, () =>
        {
            if (world.Running && world.Fights > 0 && world.Fights == world.Initiates)
            {
                world.Running = false;
            }
        });

        Assert.True(run.Finished);
        Assert.Equal(LeveFailure.Failed, run.Failure);
        Assert.Equal(retries + 1, world.Initiates);
        Assert.Equal(retries + 1, run.FailedAttempts);
    }

    [Fact]
    public void AStartThatCantBeReachedIsOnlyTriedAgainAfterAFight()
    {
        var world = new FakeWorld { StartUnreachable = true };
        var run = new LeveRun(world, () => now, 3);
        run.Start();
        run.Update();
        world.InCombat = true;
        Run(run, 5_000);
        Assert.Equal((false, 1), (run.Finished, world.StartTrips));

        world.InCombat = false;
        Run(run, 30_000);
        Assert.Equal((LeveFailure.Travel, "no route", 2), (run.Failure, run.Detail, world.StartTrips));
    }

    [Fact]
    public void ObjectsAreOnlyFetchedOutOfCombat()
    {
        var world = new FakeWorld { AtStart = true, Running = true, InCombat = true, ObjectWaiting = true };
        var run = new LeveRun(world, () => now, 3);
        run.Start();
        Run(run, 3_000);
        Assert.Equal(0, world.ObjectTrips);

        world.InCombat = false;
        Run(run, 1_000);
        Assert.Equal(1, world.ObjectTrips);

        world.ObjectInReach = true;
        Run(run, 2_000);
        Assert.False(world.Travelling);
        Assert.True(world.Uses > 0);
    }

    [Fact]
    public void BossModRestsWhileWalking()
    {
        var world = new FakeWorld { AtStart = true, Running = true, ObjectWaiting = true };
        var run = new LeveRun(world, () => now, 3);
        run.Start();
        Run(run, 1_000);
        Assert.Equal((true, true), (world.Travelling, world.Paused));

        world.InCombat = true;
        Run(run, 1_000);
        Assert.Equal((false, false, 1, 0), (world.Travelling, world.Paused, world.Fights, world.Stops));
    }

    [Fact]
    public void AnObjectThatCantBeReachedStopsWithTheReason()
    {
        var world = new FakeWorld { TravelError = "old trip", AtStart = true, Running = true, ObjectWaiting = true };
        var run = new LeveRun(world, () => now, 3);
        run.Start();
        Run(run, 1_000);
        Assert.Equal((false, 1), (run.Finished, world.ObjectTrips));

        (world.Travelling, world.TravelError) = (false, "no route");
        Run(run, 1_000);
        Assert.Equal((LeveFailure.Travel, "no route", 1), (run.Failure, run.Detail, world.ObjectTrips));
    }

    [Fact]
    public void ALeveFinishedByHandGoesStraightToTheHandIn()
    {
        var world = new FakeWorld { Complete = true };
        var run = new LeveRun(world, () => now, 3);
        run.Start();
        Run(run, 1_000);
        Assert.True(run.Finished);
        Assert.Equal(LeveFailure.None, run.Failure);
        Assert.Equal(0, world.StartTrips + world.Initiates);
    }

    [Fact]
    public void AFailedLeveThatOffersTheRideBackCountsAsAFailedAttempt()
    {
        var world = new FakeWorld { AtStart = true, Running = true };
        var run = new LeveRun(world, () => now, 0);
        run.Start();
        Run(run, 1_000);
        world.ReturnOffered = true;
        Run(run, 3_000);
        Assert.True(run.Finished);
        Assert.Equal(LeveFailure.Failed, run.Failure);
        Assert.Equal(1, world.Returns);
        Assert.Equal(1, world.Stops);
    }

    [Fact]
    public void AProtectionLeveGuardsTheNearestSpotAndMovesOnWhenQuiet()
    {
        Vector3 near = new(10, 0, 0), far = new(100, 0, 0);
        var world = new FakeWorld { AtStart = true, Running = true, GuardSpots = [far, near] };
        var run = new LeveRun(world, () => now, 3);
        run.Start();
        Run(run, 1_000);
        Assert.Equal([near], world.SpotTrips);

        (world.PlayerPosition, world.Travelling, world.LeveMobsNearby) = (near, false, true);
        Run(run, 20_000);
        Assert.Single(world.SpotTrips);

        world.LeveMobsNearby = false;
        Run(run, 10_000);
        Assert.Equal([near, far], world.SpotTrips);
    }

    [Fact]
    public void ALeveWithAFollowerGuidesItInsteadOfWalkingToTheAreas()
    {
        var world = new FakeWorld { AtStart = true, Running = true, GuardSpots = [new(100, 0, 0)], Guiding = true, Follower = Vector3.Zero, GuideGoal = new(100, 0, 0), PlayerPosition = new(18, 0, 0) };
        var run = new LeveRun(world, () => now, 3);
        run.Start();
        Run(run, 10_000);
        Assert.Empty(world.SpotTrips);
        Assert.InRange(world.Beckons, 1, 4);
    }

    [Fact]
    public void BossModOnlyFightsNearTheFollower()
    {
        var world = new FakeWorld { AtStart = true, Running = true, Guiding = true, Follower = Vector3.Zero, PlayerPosition = new(9, 0, 0) };
        var run = new LeveRun(world, () => now, 3);
        run.Start();
        Run(run, 2_000);
        Assert.Equal((1, true, 0), (world.Fights, world.Paused, world.Walks));

        world.LeveMobsNearby = true;
        Run(run, 1_000);
        Assert.False(world.Paused);

        (world.LeveMobsNearby, world.InCombat) = (false, true);
        Run(run, 1_000);
        Assert.False(world.Paused);

        world.InCombat = false;
        Run(run, 1_000);
        Assert.True(world.Paused);
    }

    [Fact]
    public void ARideToALeveAreaEndsOnFootWhenMobsAreNearby()
    {
        var world = new FakeWorld { AtStart = true, Running = true, GuardSpots = [new(100, 0, 0)] };
        var run = new LeveRun(world, () => now, 3);
        run.Start();
        Run(run, 1_000);
        world.Mounted = true;
        Run(run, 2_000);
        Assert.True(world.Mounted);

        world.LeveMobsNearby = true;
        Run(run, 2_000);
        Assert.False(world.Travelling);
        Assert.False(world.Mounted);
    }

    [Fact]
    public void ALeveThatStandsStillKeepsLoggingWhy()
    {
        List<string> log = [];
        var run = new LeveRun(new FakeWorld { AtStart = true, Running = true }, () => now, 3, log.Add);
        run.Start();
        Run(run, 25_000);
        Assert.Equal(3, log.Count(line => line.StartsWith("combat False", StringComparison.Ordinal)));
    }

    [Fact]
    public void ALeveNoLongerInTheJournalStops()
    {
        var world = new FakeWorld { Held = false };
        var run = new LeveRun(world, () => now, 3);
        run.Start();
        Run(run, 1_000);
        Assert.Equal(LeveFailure.NotHeld, run.Failure);
    }

    [Fact]
    public void DyingStopsTheLeve()
    {
        var world = new FakeWorld { AtStart = true, Running = true };
        var run = new LeveRun(world, () => now, 3);
        run.Start();
        Run(run, 1_000);
        world.Dead = true;
        Run(run, 1_000);
        Assert.Equal(LeveFailure.Died, run.Failure);
        Assert.Equal(1, world.Stops);
    }
}

public class LeveQuestTests
{
    private const uint Target = 849;
    private const uint Summon = 848;
    private const uint Penetration = 859;

    private sealed class Done(Action effect, string? why = null) : IRun
    {
        public string? Why => why;
        public bool Finished { get; private set; }
        public void Start() { }
        public void Update()
        {
            effect();
            Finished = true;
        }

        public void Abort() => Finished = true;
    }

    private sealed class FakeSteps : ILeveSteps
    {
        public HashSet<uint> Journal = [];
        public List<uint> OnList = [Summon, Penetration];
        public HashSet<uint> Doable = [Target, Summon];
        public bool CanAccept { get; set; } = true;
        public List<string> Calls = [];
        public string? FailAt;
        public int RotationsUntilOffered = 1;

        public bool Held(uint leve) => Journal.Contains(leve);
        public bool CanDo(uint leve) => Doable.Contains(leve);
        public IReadOnlyList<uint> Offered(uint leve) => OnList;

        public IRun Accept(uint leve, bool takeFiller) => Step($"accept {leve}", () =>
        {
            if (OnList.Contains(leve))
            {
                Journal.Add(leve);
            }
            else if (takeFiller && OnList.FirstOrDefault(other => CanDo(other) && !Held(other)) is var filler and not 0)
            {
                Journal.Add(filler);
            }
        });

        public IRun Run(uint leve) => Step($"run {leve}", () => { });

        public IRun Collect(uint leve) => Step($"collect {leve}", () =>
        {
            Journal.Remove(leve);
            if (leve != Target && --RotationsUntilOffered == 0)
            {
                OnList = [Target, .. OnList];
            }
        });

        public string? Why(IRun run) => ((Done)run).Why;

        private Done Step(string call, Action effect)
        {
            Calls.Add(call);
            return new Done(effect, call == FailAt ? "failed" : null);
        }
    }

    private static LeveQuest Run(FakeSteps steps, int rotations = 3)
    {
        var quest = new LeveQuest(steps, Target, rotations);
        quest.Start();
        for (var tick = 0; tick < 100 && !quest.Finished; tick++)
        {
            quest.Update();
        }

        Assert.True(quest.Finished);
        return quest;
    }

    [Fact]
    public void AnOfferedLeveIsAcceptedDoneAndHandedIn()
    {
        var steps = new FakeSteps { OnList = [Target] };
        var quest = Run(steps);
        Assert.Equal(LeveQuestFailure.None, quest.Failure);
        Assert.Equal([$"accept {Target}", $"run {Target}", $"collect {Target}"], steps.Calls);
    }

    [Fact]
    public void ALeveAlreadyInTheJournalIsNotAcceptedAgain()
    {
        var steps = new FakeSteps { Journal = [Target] };
        Run(steps);
        Assert.Equal([$"run {Target}", $"collect {Target}"], steps.Calls);
    }

    [Fact]
    public void AMissingLeveIsBroughtUpByDoingAnotherOneFirst()
    {
        var steps = new FakeSteps();
        var quest = Run(steps);
        Assert.Equal(LeveQuestFailure.None, quest.Failure);
        Assert.Equal(Summon, quest.Filler);
        Assert.Equal(
            [$"accept {Target}", $"run {Summon}", $"collect {Summon}", $"accept {Target}", $"run {Target}", $"collect {Target}"],
            steps.Calls);
    }

    [Fact]
    public void OnlyLevesReliquaryCanDoAreUsedToChangeTheList()
    {
        var steps = new FakeSteps { Doable = [Target] };
        var quest = Run(steps);
        Assert.Equal(LeveQuestFailure.NotOffered, quest.Failure);
        Assert.Equal([$"accept {Target}"], steps.Calls);
    }

    [Fact]
    public void ChangingTheListStopsAfterTheGivenTries()
    {
        var steps = new FakeSteps { RotationsUntilOffered = 10 };
        var quest = Run(steps, rotations: 2);
        Assert.Equal(LeveQuestFailure.NotOffered, quest.Failure);
        Assert.Equal(3, steps.Calls.Count(call => call == $"accept {Target}"));
        Assert.Equal(2, steps.Calls.Count(call => call == $"collect {Summon}"));
    }

    [Fact]
    public void ALeveThatLeftTheListAfterBeingAcceptedStillCountsAsOffered()
    {
        var seen = false;
        Assert.False(GameLeveBoard.NotOffered([850, 849], 849, ref seen));
        Assert.False(GameLeveBoard.NotOffered([850], 849, ref seen));

        var never = false;
        Assert.False(GameLeveBoard.NotOffered([], 849, ref never));
        Assert.True(GameLeveBoard.NotOffered([850], 849, ref never));
    }

    [Fact]
    public void ALeveReliquaryCantDoIsOnlyAccepted()
    {
        var steps = new FakeSteps { OnList = [Target], Doable = [] };
        var quest = Run(steps);
        Assert.Equal(LeveQuestFailure.None, quest.Failure);
        Assert.Equal([$"accept {Target}"], steps.Calls);
    }

    [Fact]
    public void NoAllowanceLeftStopsBeforeTalking()
    {
        var steps = new FakeSteps { CanAccept = false };
        var quest = Run(steps);
        Assert.Equal(LeveQuestFailure.NoAllowance, quest.Failure);
        Assert.Empty(steps.Calls);
    }

    [Fact]
    public void AFailedStepStopsWithItsReason()
    {
        var steps = new FakeSteps { OnList = [Target], FailAt = $"run {Target}" };
        var quest = Run(steps);
        Assert.Equal(LeveQuestFailure.Step, quest.Failure);
        Assert.Equal("failed", quest.Detail);
        Assert.Equal([$"accept {Target}", $"run {Target}"], steps.Calls);
    }

    [Theory]
    [InlineData(220, 693, null)]
    [InlineData(687, 220, null)]
    [InlineData(220, 0, 693)]
    [InlineData(17, 220, 17)]
    [InlineData(17, 17, null)]
    public void AnyStarterCityLeveQuestCountsForTheOthers(int quest, int done, int? missing) =>
        Assert.Equal((uint?)missing, LeveUnlock.Missing((uint)quest, id => id == done, id => id == 693));

    [Fact]
    public void AsksForTheLevemetesOwnQuestWhenNoStarterIsOpen() =>
        Assert.Equal(220u, LeveUnlock.Missing(220, _ => false, _ => false));
}
