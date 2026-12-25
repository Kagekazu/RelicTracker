using System.Numerics;
using RelicTracker.Runner;
using RelicTracker.Runner.Fates;
using Xunit;

namespace RelicTracker.Tests;

public class FateFarmTests
{
    private bool dropped;
    private long now;

    private static FateInfo Fate(ushort id, float x, int level = 40, long left = 600, int progress = 0, bool escort = false, bool waiting = false, bool boss = false, bool quest = false) =>
        new(id, new(x, 0, 0), 20, level, left, progress, escort, waiting, boss, quest);

    private sealed class FakeWorld : IFateWorld
    {
        public uint Territory { get; set; } = 134;
        public Vector3 PlayerPosition { get; set; }
        public int PlayerLevel { get; set; } = 50;
        public bool Dead { get; set; }
        public bool InCombat { get; set; }
        public bool BoundByDuty => false;
        public List<FateInfo> FateList = [];
        public IReadOnlyList<FateInfo> Fates => FateList;
        public ushort CurrentFate { get; set; }
        public bool Travelling { get; set; }
        public bool TravelPausing { get; set; }
        public bool TravelIdle { get; set; }
        public List<uint> ZoneTrips = [];
        public List<Vector3> FateTrips = [];
        public List<float> Radii = [];
        public int Starts, Stops;

        public string? TravelToZone(uint territory)
        {
            ZoneTrips.Add(territory);
            Territory = InCombat ? Territory : territory;
            return null;
        }

        public List<bool> Heights = [];

        public string? TravelToFate(uint territory, Vector3 position, float radius, bool includeHeight)
        {
            FateTrips.Add(position);
            Radii.Add(radius);
            Heights.Add(includeHeight);
            Travelling = true;
            return null;
        }

        public List<Vector3> Walks = [];
        public Vector3? Escort { get; set; }
        public bool Mobs { get; set; }
        public bool Paused { get; set; }
        public void FollowEscort(ushort fate, Vector3 spot, float reach, float gap)
        {
            Walks.Add(spot);
            Travelling = true;
        }

        public Vector3? EscortNpc(ushort fate) => Escort;
        public bool MobsNear(ushort fate, Vector3 spot, float range) => Mobs;
        public void PauseFighting(bool pause) => Paused = pause;
        public void StopTravel() => Travelling = false;
        public bool Mounted { get; set; }
        public int Dismounts;
        public void Dismount() => Dismounts++;
        public string? TravelError { get; set; }
        public bool TravelStopped { get; set; }
        public string? StartFighting() { Starts++; return null; }
        public int Keeps;
        public void KeepFighting() => Keeps++;
        public void StopFighting() => Stops++;
        public int Untargets;
        public void ClearTarget() => Untargets++;
        public int RepairTicks, RepairStops;
        public bool Repairing() => RepairTicks > 0 && RepairTicks-- > 0;
        public void StopRepair() => RepairStops++;
        public List<ushort> FateStarts = [];

        public string? StartFate(ushort fate)
        {
            FateStarts.Add(fate);
            return null;
        }

        public int TalkSkips;
        public void AnswerFateNpc() => TalkSkips++;
    }

    private void Run(FateFarm farm, long ms)
    {
        for (long end = now + ms; now < end && !farm.Finished; now += 100)
        {
            farm.Update();
        }
    }

    [Fact]
    public void PicksTheNearestJoinableFate()
    {
        List<FateInfo> fates =
        [
            Fate(1, 10, escort: true),
            Fate(2, 20, level: 60),
            Fate(3, 30, left: 60),
            Fate(4, 40, progress: 80),
            Fate(5, 90),
            Fate(6, 50),
        ];

        Assert.Equal((ushort)6, FateFarm.Pick(fates, Vector3.Zero, 50)?.Id);
        Assert.Null(FateFarm.Pick([Fate(1, 10, escort: true)], Vector3.Zero, 50));
        Assert.Equal((ushort)5, FateFarm.Pick(fates, Vector3.Zero, 50, [5])?.Id);
        Assert.Equal((ushort)1, FateFarm.Pick(fates, Vector3.Zero, 50, [1])?.Id);
    }

    [Fact]
    public void TheStartNpcsTalkIsStillSkippedOnceTheFateRuns()
    {
        var world = new FakeWorld { FateList = [Fate(7, 10, waiting: true)] };
        var farm = new FateFarm(world, () => now, () => [134], () => false, [7]);
        farm.Start();
        Run(farm, 1_000);
        Assert.Equal(FarmActivity.Starting, farm.Activity);
        var before = world.TalkSkips;
        Run(farm, 3_000);
        Assert.Equal(before, world.TalkSkips);

        world.FateList = [Fate(7, 10)];
        world.CurrentFate = 7;
        Run(farm, 2_000);
        Assert.Equal(FarmActivity.Fighting, farm.Activity);
        Assert.InRange(world.TalkSkips - before, 3, 5);
    }

    [Fact]
    public void BossFatesAreOnlyDoneWhenTheBookAsksForThem()
    {
        List<FateInfo> fates = [Fate(1, 10, boss: true), Fate(2, 30)];
        Assert.Equal((ushort)2, FateFarm.Pick(fates, Vector3.Zero, 50)?.Id);
        Assert.Equal((ushort)1, FateFarm.Pick(fates, Vector3.Zero, 50, [1])?.Id);
    }

    [Fact]
    public void AnUnrelatedFateIsLeftAloneWhileWaitingForABookFate()
    {
        var world = new FakeWorld { Territory = 134, FateList = [Fate(9, 50), Fate(10, 60, waiting: true)], CurrentFate = 9 };
        var farm = new FateFarm(world, () => now, () => [134], () => false, [7]);
        farm.Start();
        Run(farm, 60_000);
        Assert.Equal((0, 0, 0), (world.FateTrips.Count, world.FateStarts.Count, world.Starts));

        world.FateList = [Fate(9, 50), Fate(7, 100)];
        Run(farm, 1_000);
        Assert.Equal([new Vector3(100, 0, 0)], world.FateTrips);
    }

    [Fact]
    public void AFateWaitingForItsNpcIsStartedThenJoined()
    {
        var world = new FakeWorld { Territory = 134, FateList = [Fate(7, 100, waiting: true)] };
        var farm = new FateFarm(world, () => now, () => [134], () => false, [7]);
        farm.Start();
        Run(farm, 3_000);
        Assert.True(world.FateStarts.Count >= 2);
        Assert.Empty(world.FateTrips);

        world.FateList = [Fate(7, 100)];
        Run(farm, 1_000);
        Assert.Equal([new Vector3(100, 0, 0)], world.FateTrips);
    }

    [Fact]
    public void AFlickeringFateIsNotLeft()
    {
        var world = new FakeWorld { FateList = [Fate(7, 10), Fate(8, 100)], CurrentFate = 7 };
        var farm = new FateFarm(world, () => now, () => [134]);
        farm.Start();
        Run(farm, 1_000);
        for (var flicker = 0; flicker < 20; flicker++)
        {
            world.CurrentFate = (ushort)(flicker % 2 == 0 ? 0 : 7);
            Run(farm, 200);
        }

        Assert.Equal((FarmActivity.Fighting, (ushort)7), (farm.Activity, farm.CurrentFate));
        Assert.Equal((1, 0), (world.Starts, world.Stops));

        world.CurrentFate = 0;
        Run(farm, 4_000);
        Assert.Equal(1, world.Stops);
    }

    [Fact]
    public void AGivenUpFateIsTriedAgainWhenItComesBack()
    {
        var world = new FakeWorld { FateList = [Fate(7, 100, left: 0, waiting: true)] };
        var farm = new FateFarm(world, () => now, () => [134]);
        farm.Start();
        Run(farm, 130_000);
        Assert.Equal((ushort)7, farm.LeftAlone?.Fate);

        world.FateList = [];
        Run(farm, 16 * 60_000);
        world.FateList = [Fate(7, 100)];
        Run(farm, 1_000);
        Assert.Equal(new Vector3(100, 0, 0), Assert.Single(world.FateTrips));
    }

    [Fact]
    public void AFateThatNeverStartsIsSkipped()
    {
        var world = new FakeWorld { Territory = 134, FateList = [Fate(7, 100, waiting: true)] };
        var farm = new FateFarm(world, () => now, () => [134], () => false, [7]);
        farm.Start();
        Run(farm, 130_000);
        var tries = world.FateStarts.Count;
        Run(farm, 10_000);
        Assert.Equal(tries, world.FateStarts.Count);
    }

    [Fact]
    public void TravelsFightsAndStopsWhenTheDropIsIn()
    {
        var world = new FakeWorld { Territory = 1, FateList = [Fate(7, 100)] };
        var farm = new FateFarm(world, () => now, () => [134], () => dropped);
        farm.Start();

        Run(farm, 500);
        Assert.Equal([134u], world.ZoneTrips);
        Assert.Single(world.FateTrips);

        world.CurrentFate = 7;
        Run(farm, 500);
        Assert.Equal(1, world.Starts);

        dropped = true;
        Run(farm, 200);
        Assert.True(farm.Finished);
        Assert.Equal(FarmFailure.None, farm.Failure);
        Assert.Equal(1, world.Stops);
    }

    [Fact]
    public void GoesForTheMiddleAndSettlesForInsideWhenThatCantBeReached()
    {
        var world = new FakeWorld { FateList = [Fate(7, 100)] };
        var farm = new FateFarm(world, () => now, () => [134], () => false);
        farm.Start();
        Run(farm, 500);

        world.Travelling = false;
        Run(farm, 6_000);

        Assert.Equal([5f, 10f], world.Radii);
        Assert.Equal([false, true], world.Heights);
    }

    [Fact]
    public void LandsBeforeFighting()
    {
        var world = new FakeWorld { FateList = [Fate(7, 100)], Mounted = true };
        var farm = new FateFarm(world, () => now, () => [134], () => false);
        farm.Start();
        Run(farm, 2_000);

        world.CurrentFate = 7;
        Run(farm, 2_000);
        Assert.True(world.Travelling);
        Assert.Equal((0, 0), (world.Dismounts, world.Starts));

        world.Travelling = false;
        Run(farm, 2_000);
        Assert.Equal((2, 0), (world.Dismounts, world.Starts));

        world.Mounted = false;
        Run(farm, 500);
        Assert.Equal((2, 1), (world.Dismounts, world.Starts));
    }

    [Fact]
    public void AFinishedFateStopsTheFightAndPicksAnother()
    {
        var world = new FakeWorld { FateList = [Fate(7, 100)], CurrentFate = 7 };
        var farm = new FateFarm(world, () => now, () => [134], () => false);
        farm.Start();
        Run(farm, 300);
        Assert.Equal(1, world.Starts);

        world.FateList = [Fate(8, 50)];
        world.CurrentFate = 0;
        Run(farm, 300);

        Assert.Equal(1, world.Stops);
        Assert.Contains(new Vector3(50, 0, 0), world.FateTrips);
    }

    [Fact]
    public void BookFatesMoveOnWhenAZoneKeepsFinishingThemWithoutCredit()
    {
        var world = new FakeWorld { Territory = 134 };
        var farm = new FateFarm(world, () => now, () => [134, 135], () => false, [1, 2, 3, 4]);
        farm.Start();
        for (ushort fate = 1; fate <= FateFarm.BookFatesPerZone; fate++)
        {
            world.FateList = [Fate(fate, 10)];
            world.CurrentFate = fate;
            Run(farm, 300);
            world.FateList = [];
            world.CurrentFate = 0;
            Run(farm, 300);
        }

        Assert.Equal(135u, farm.CurrentZone);
        Assert.Contains(135u, world.ZoneTrips);
    }

    [Fact]
    public void AZoneThatCantBeReachedFailsWithoutAnotherTry()
    {
        var world = new StuckWorld { Territory = 1 };
        var farm = new FateFarm(world, () => now, () => [134], () => false);
        farm.Start();

        Run(farm, 60_000);

        Assert.Equal((FarmFailure.Travel, "no route", 1), (farm.Failure, farm.Detail, world.ZoneTrips.Count));
    }

    [Fact]
    public void AZoneTripAFightCutShortStartsOverAfterwards()
    {
        var world = new StuckWorld { Territory = 1 };
        var farm = new FateFarm(world, () => now, () => [134], () => false);
        farm.Start();
        farm.Update();
        world.InCombat = true;
        Run(farm, 5_000);
        Assert.Equal((false, 1), (farm.Finished, world.ZoneTrips.Count));

        world.InCombat = false;
        farm.Update();
        Assert.Equal((false, 2), (farm.Finished, world.ZoneTrips.Count));
    }

    [Fact]
    public void ARouteThePlayerStopsIsNotStartedAgain()
    {
        var world = new StuckWorld { Territory = 1, TravelStopped = true };
        var farm = new FateFarm(world, () => now, () => [134], () => false);
        farm.Start();
        Run(farm, 60_000);
        Assert.Equal((FarmFailure.Travel, "no route", 0), (farm.Failure, farm.Detail, world.ZoneTrips.Count));
    }

    [Fact]
    public void HangingAboveTheFateEachRetryGoesLower()
    {
        var world = new FakeWorld { FateList = [new(7, Vector3.Zero, 53.5f, 40, 600, 0, false)], PlayerPosition = new(0, 24, 0) };
        var farm = new FateFarm(world, () => now, () => [134], () => false);
        farm.Start();
        while (world.Radii.Count < 4)
        {
            Assert.InRange(now, 0, 60_000);
            Run(farm, 100);
            if (world.Travelling)
            {
                world.Travelling = false;
                world.PlayerPosition = new(0, world.Heights[^1] ? Math.Min(world.PlayerPosition.Y, world.Radii[^1]) : 24, 0);
            }
        }

        Assert.Equal([5f, 12f, 6f, 3f], world.Radii);
        Assert.Equal([false, true, true, true], world.Heights);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFateThatCantBeReachedIsSkippedButABookFateStopsWithTheReason(bool book)
    {
        var world = new FakeWorld { FateList = [Fate(7, 100)] };
        var farm = new FateFarm(world, () => now, () => [134], () => false, book ? [7] : null);
        farm.Start();
        Run(farm, 500);
        (world.Travelling, world.TravelError) = (false, "no route");
        Run(farm, 6_000);
        world.Travelling = false;
        Run(farm, 30_000);

        Assert.Equal([5f, 10f], world.Radii);
        Assert.Equal((book, book ? FarmFailure.Travel : FarmFailure.None, book ? "no route" : null), (farm.Finished, farm.Failure, farm.Detail));
    }

    [Theory]
    [InlineData(120_000L)]
    [InlineData(0L)]
    public void StaysForTheSecondFateOfAChain(long checkMs)
    {
        var world = new FakeWorld { FateList = [Fate(610, 100), Fate(20, 10)], CurrentFate = 610 };
        var farm = new FateFarm(world, () => now, () => [134, 135], () => false, [611, 610], checkMs: checkMs, leadIns: [610]);
        farm.Start();
        Run(farm, 300);
        Assert.Equal(610, farm.CurrentFate);

        (world.FateList, world.CurrentFate) = ([Fate(20, 10)], 0);
        Run(farm, FateFarm.LeadInWaitMs - 5_000);
        Assert.Equal((false, 0, 134u), (farm.Finished, farm.CurrentFate, farm.CurrentZone));
        Assert.Empty(world.ZoneTrips);

        world.FateList = [Fate(20, 10), Fate(611, 300)];
        Run(farm, 300);
        Assert.Equal(611, farm.CurrentFate);
    }

    [Fact]
    public void LeavesWhenTheSecondFateOfAChainNeverComes()
    {
        var world = new FakeWorld { FateList = [Fate(610, 100)], CurrentFate = 610 };
        var farm = new FateFarm(world, () => now, () => [134], () => false, [611, 610], checkMs: 0, leadIns: [610]);
        farm.Start();
        Run(farm, 300);
        (world.FateList, world.CurrentFate) = ([], 0);
        Run(farm, FateFarm.LeadInWaitMs + 2_000);
        Assert.True(farm.Finished);
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 0)]
    public void TheTargetIsDroppedAfterAFateButNotWhenThePlayerStops(bool drop, bool stopped, int untargets)
    {
        var world = new FakeWorld { FateList = [Fate(7, 100)], CurrentFate = 7 };
        var farm = new FateFarm(world, () => now, () => [134], () => dropped);
        farm.Start();
        Run(farm, 300);
        Assert.Equal((1, 0), (world.Starts, world.Untargets));

        if (stopped)
        {
            farm.Abort();
        }

        dropped = drop;
        (world.FateList, world.CurrentFate) = ([], 0);
        Run(farm, 2_000);
        Assert.Equal((1, untargets), (world.Stops, world.Untargets));
    }

    private (FakeWorld World, FateFarm Farm) Escorting(Func<bool>? done = null)
    {
        var world = new FakeWorld { FateList = [Fate(642, 0, escort: true)], CurrentFate = 642 };
        var farm = new FateFarm(world, () => now, () => [134], done ?? (() => false), [642]);
        farm.Start();
        Run(farm, 500);
        Assert.Equal(FarmActivity.Fighting, farm.Activity);
        return (world, farm);
    }

    [Fact]
    public void AnEscortedNpcIsFollowedWithBossModPaused()
    {
        var (world, farm) = Escorting();
        world.Escort = new(11, 0, 0);
        Run(farm, 2_000);
        Assert.Empty(world.Walks);

        world.Escort = new(13, 0, 0);
        Run(farm, 300);
        Assert.Equal((1, new Vector3(13, 0, 0), true), (world.Walks.Count, world.Walks[0], world.Paused));

        (world.PlayerPosition, world.Travelling) = (new(10, 0, 0), false);
        Run(farm, 2_000);
        Assert.Equal((1, false), (world.Walks.Count, world.Paused));

        world.Escort = null;
        world.FateList = [Fate(642, 40, escort: true)];
        Run(farm, 300);
        Assert.Equal(new Vector3(40, 0, 0), world.Walks[^1]);
    }

    [Fact]
    public void AttackersNearTheEscortedNpcAreFoughtBeforeWalkingOn()
    {
        var (world, farm) = Escorting();
        (world.Escort, world.Mobs) = (new(15, 0, 0), true);
        Run(farm, 2_000);
        Assert.Empty(world.Walks);

        world.Escort = new(25, 0, 0);
        Run(farm, 300);
        Assert.Equal((1, true, true), (world.Walks.Count, world.Travelling, world.Paused));

        world.PlayerPosition = new(14, 0, 0);
        Run(farm, 300);
        Assert.Equal((1, false, false), (world.Walks.Count, world.Travelling, world.Paused));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFarmThatEndsWhileFollowingLeavesNothingPaused(bool inCombat)
    {
        var isDone = false;
        var (world, farm) = Escorting(() => isDone);
        world.Escort = new(30, 0, 0);
        Run(farm, 300);
        Assert.True(world.Paused);

        (isDone, world.InCombat) = (true, inCombat);
        Run(farm, 3_000);
        Assert.Equal((!inCombat, false), (farm.Finished, world.Travelling));
        Assert.True(inCombat ? !world.Paused : world.Stops == 1);
    }

    [Fact]
    public void SaysWhatItIsDoingAndWhichFateItLeavesAlone()
    {
        var world = new FakeWorld { FateList = [Fate(7, 100, boss: true), Fate(8, 200, level: 60)] };
        var farm = new FateFarm(world, () => now, () => [134]);
        farm.Start();
        Run(farm, 500);
        Assert.Equal((FarmActivity.Waiting, ((ushort)7, FateSkip.BossOrEscort)), (farm.Activity, farm.LeftAlone!.Value));

        world.FateList = [Fate(336, 50, quest: true)];
        Assert.Equal(((ushort)336, FateSkip.QuestOnly), farm.LeftAlone!.Value);
        world.FateList = [Fate(8, 200, level: 60)];
        Assert.Equal(((ushort)8, FateSkip.TooHigh), farm.LeftAlone!.Value);
        world.FateList = [Fate(9, 200, left: 60)];
        Assert.Equal(((ushort)9, FateSkip.AlmostOver), farm.LeftAlone!.Value);

        world.FateList = [Fate(10, 50)];
        Run(farm, 300);
        Assert.Equal((FarmActivity.ToFate, true), (farm.Activity, farm.LeftAlone is null));
        world.CurrentFate = 10;
        Run(farm, 300);
        Assert.Equal(FarmActivity.Fighting, farm.Activity);
    }

    [Fact]
    public void AnAttackDuringThePauseBeforeATeleportIsFoughtOff()
    {
        var world = new FakeWorld { Territory = 1, InCombat = true, Travelling = true, TravelPausing = true };
        var farm = new FateFarm(world, () => now, () => [134]);
        farm.Start();
        (world.Travelling, world.TravelPausing) = (true, true);
        Run(farm, 100);
        Assert.False(world.Travelling);
        world.TravelPausing = false;
        Run(farm, 200);
        Assert.Equal((1, FarmActivity.FightingOff), (world.Starts, farm.Activity));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAttackThatHoldsUpATripIsFoughtOffBeforeTravellingOn(bool toZone)
    {
        var world = new FakeWorld { FateList = [Fate(7, 100)] };
        var farm = new FateFarm(world, () => now, () => [134]);
        farm.Start();
        Run(farm, 300);
        if (toZone)
        {
            world = new FakeWorld { Territory = 1, Travelling = true };
            farm = new FateFarm(world, () => now, () => [134]);
            farm.Start();
            world.Travelling = true;
        }

        world.InCombat = true;
        Run(farm, 10_000);
        Assert.Equal((true, 0), (world.Travelling, world.Starts));

        world.TravelIdle = true;
        Run(farm, 2_000);
        Assert.Equal((true, 0), (world.Travelling, world.Starts));
        Run(farm, 1_500);
        Assert.Equal((false, 1, FarmActivity.FightingOff), (world.Travelling, world.Starts, farm.Activity));

        (world.InCombat, world.TravelIdle) = (false, false);
        Run(farm, 300);
        Assert.Equal((1, false), (world.Stops, farm.Finished));
        Assert.Equal(toZone ? 1 : 2, toZone ? world.ZoneTrips.Count : world.FateTrips.Count);
    }

    private sealed class StuckWorld : IFateWorld
    {
        public uint Territory { get; set; }
        public Vector3 PlayerPosition => Vector3.Zero;
        public int PlayerLevel => 50;
        public bool Dead => false;
        public bool InCombat { get; set; }
        public bool BoundByDuty => false;
        public IReadOnlyList<FateInfo> Fates => [];
        public ushort CurrentFate => 0;
        public bool Travelling => false;
        public bool TravelPausing => false;
        public bool TravelIdle => false;
        public string TravelError => "no route";
        public bool TravelStopped { get; init; }
        public List<uint> ZoneTrips = [];
        public string? TravelToZone(uint territory) { ZoneTrips.Add(territory); return null; }
        public string? TravelToFate(uint territory, Vector3 position, float radius, bool includeHeight) => null;
        public void FollowEscort(ushort fate, Vector3 spot, float reach, float gap) { }
        public Vector3? EscortNpc(ushort fate) => null;
        public bool MobsNear(ushort fate, Vector3 spot, float range) => false;
        public void PauseFighting(bool pause) { }
        public void StopTravel() { }
        public bool Mounted => false;
        public void Dismount() { }
        public string? StartFighting() => null;
        public string? StartFate(ushort fate) => null;
        public void AnswerFateNpc() { }
        public void KeepFighting() { }
        public void StopFighting() { }
        public void ClearTarget() { }
        public bool Repairing() => false;
        public void StopRepair() { }
    }

    [Fact]
    public void WornGearIsRepairedBetweenFatesButNotInsideOne()
    {
        var now = 0L;
        var world = new FakeWorld { FateList = [Fate(7, 100)], RepairTicks = 3 };
        var farm = new FateFarm(world, () => now, () => [134]);
        farm.Start();
        for (var tick = 0; tick < 4; tick++, now += 100)
        {
            farm.Update();
            Assert.Empty(world.FateTrips);
        }

        for (var tick = 0; tick < 4; tick++, now += 100)
        {
            farm.Update();
        }

        Assert.Single(world.FateTrips);

        world = new() { FateList = [Fate(7, 100)], CurrentFate = 7, RepairTicks = 3 };
        farm = new(world, () => now, () => [134]);
        farm.Start();
        farm.Update();
        farm.Update();
        Assert.Equal(3, world.RepairTicks);

        world = new() { RepairTicks = 3 };
        farm = new(world, () => now, () => [134]);
        farm.Start();
        farm.Update();
        farm.Update();
        farm.Abort();
        Assert.Equal(1, world.RepairStops);
    }

    [Fact]
    public void ThePresetIsKeptOnWhileFighting()
    {
        var world = new FakeWorld { FateList = [Fate(7, 100)], CurrentFate = 7 };
        var farm = new FateFarm(world, () => now, () => [134], () => false);
        farm.Start();
        Run(farm, 5_000);

        Assert.Equal(1, world.Starts);
        Assert.InRange(world.Keeps, 3, 5);
    }

    [Fact]
    public void DeathStopsTheRun()
    {
        var world = new FakeWorld { FateList = [Fate(7, 100)], CurrentFate = 7 };
        var farm = new FateFarm(world, () => now, () => [134], () => false);
        farm.Start();
        Run(farm, 300);

        world.Dead = true;
        Run(farm, 200);

        Assert.Equal(FarmFailure.Died, farm.Failure);
        Assert.Equal(1, world.Stops);
    }

    [Fact]
    public void AQuietZoneMovesOnAndIsTriedAgainLater()
    {
        var world = new FakeWorld { Territory = 134 };
        var farm = new FateFarm(world, () => now, () => [134, 135]);
        farm.Start();

        Run(farm, 50_000);
        Assert.Empty(world.ZoneTrips);

        Run(farm, 85_000);
        Assert.Equal([135u, 134u], world.ZoneTrips);
    }

    [Fact]
    public void BookFatesWaitLongerInAQuietZone()
    {
        var world = new FakeWorld { Territory = 134 };
        var farm = new FateFarm(world, () => now, () => [134, 135], () => false, [7]);
        farm.Start();

        Run(farm, 4 * 60_000);
        Assert.Empty(world.ZoneTrips);

        Run(farm, 2 * 60_000);
        Assert.Equal([135u], world.ZoneTrips);
    }

    private FateFarm FightFate7(FakeWorld world, IReadOnlyCollection<ushort>? only, params uint[] zones)
    {
        (world.FateList, world.CurrentFate) = ([Fate(7, 100)], 7);
        var farm = new FateFarm(world, () => now, () => zones, () => false, only);
        farm.Start();
        Run(farm, 1_000);
        Assert.Equal(1, world.Starts);
        return farm;
    }

    [Fact]
    public void AFateWithoutProgressIsLeftForAnotherAndSkipped()
    {
        var world = new FakeWorld();
        var farm = FightFate7(world, null, 134);
        world.FateList.Add(Fate(8, 50));

        Run(farm, 110_000);
        Assert.Equal((0, 0), (world.Stops, world.FateTrips.Count));

        Run(farm, 15_000);
        Assert.Equal(1, world.Stops);
        Assert.Equal(new Vector3(50, 0, 0), Assert.Single(world.FateTrips));

        (world.CurrentFate, world.Travelling) = (8, false);
        Run(farm, 1_000);
        (world.CurrentFate, world.FateList) = (7, [Fate(7, 100)]);
        Run(farm, 5_000);
        Assert.Equal((2, 2), (world.Starts, world.Stops));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(60, false)]
    public void ASlowFateIsOnlyLeftWhenItIsFarFromDone(int start, bool leaves)
    {
        var world = new FakeWorld();
        var farm = FightFate7(world, null, 134, 135);
        for (var minute = 0; minute < 6; minute++)
        {
            world.FateList = [Fate(7, 100, progress: start + (minute * 3))];
            Run(farm, 60_000);
        }

        Assert.Equal(leaves, world.ZoneTrips.Contains(135u));
    }

    [Fact]
    public void AFateThatIsLeftAgainAndAgainIsSkipped()
    {
        var world = new FakeWorld();
        var farm = FightFate7(world, null, 134, 135);
        for (var exit = 1; exit <= 3; exit++)
        {
            Assert.Empty(world.ZoneTrips);
            world.CurrentFate = 0;
            Run(farm, 4_000);
            (world.CurrentFate, world.Travelling) = (7, false);
            Run(farm, 1_000);
        }

        Assert.Equal([135u], world.ZoneTrips);
        Assert.Equal((2, 3, 3), (world.FateTrips.Count, world.Starts, world.Stops));
    }

    [Fact]
    public void AStuckFateIsKeptWhenThereIsNothingElseOrABookNeedsIt()
    {
        var alone = new FakeWorld();
        Run(FightFate7(alone, null, 134), 10 * 60_000);
        Assert.Equal(0, alone.Stops);

        var book = new FakeWorld();
        Run(FightFate7(book, [7], 134, 135), 10 * 60_000);
        Assert.Equal(0, book.Stops);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FinishesTheFightBeforeLeavingOrEnding(bool last)
    {
        var world = new FakeWorld { Territory = 135, FateList = [Fate(7, 100)], CurrentFate = 7 };
        List<uint> left = last ? [135] : [135, 136];
        var farm = new FateFarm(world, () => now, () => [.. left]);
        farm.Start();
        Run(farm, 2_000);

        world.InCombat = true;
        left.Remove(135);
        (world.CurrentFate, world.FateList) = (0, []);
        Run(farm, 60_000);
        Assert.False(farm.Finished);
        Assert.Equal((0, world.Starts - 1), (world.ZoneTrips.Count, world.Stops));

        world.InCombat = false;
        Run(farm, 2_000);
        Assert.Equal(world.Starts, world.Stops);
        Assert.Equal(last ? [] : [136u], world.ZoneTrips);
        Assert.Equal((last, FarmFailure.None), (farm.Finished, farm.Failure));
    }

    [Fact]
    public void TheOverviewNamesWhatItFarmsWhatIsLeftAndWhatYouHave()
    {
        (string, uint)[] drops = [("Lion", 180), ("Ram", 134), ("Archer", 154), ("Goat", 152), ("Maiden", 148)];

        Assert.Equal("● Archer - North Shroud\n· Goat, Maiden\n✓ Lion, Ram (2 / 5)", FateFarm.Overview(drops, [154, 152, 148], 154, "North Shroud"));
        Assert.Equal("● Maiden - Central Shroud\n✓ Lion, Ram, Archer, Goat (4 / 5)", FateFarm.Overview(drops, [148], 148, "Central Shroud"));
        Assert.Equal("· Lion, Ram, Archer, Goat, Maiden", FateFarm.Overview(drops, [180, 134, 154, 152, 148], 0, string.Empty));
    }

    [Fact]
    public void ADropLeavesItsZoneAndTheLastOneEndsTheFarm()
    {
        var world = new FakeWorld { Territory = 135, FateList = [Fate(7, 100)] };
        List<uint> left = [134, 135, 136];
        var farm = new FateFarm(world, () => now, () => [.. left]);
        farm.Start();
        Assert.Equal(135u, farm.CurrentZone);

        Run(farm, 500);
        world.CurrentFate = 7;
        Run(farm, 500);
        Assert.Equal(1, world.Starts);

        left.Remove(135);
        (world.CurrentFate, world.FateList) = (0, []);
        Run(farm, 2_000);
        Assert.Equal((1, 2), (world.Stops, farm.ZonesLeft.Count));
        Assert.Equal([136u], world.ZoneTrips);

        left.Clear();
        Run(farm, 2_000);
        Assert.Equal((true, FarmFailure.None), (farm.Finished, farm.Failure));
    }

    [Fact]
    public void ACheckEndsAfterItsQuietTimeWithoutLeavingTheZone()
    {
        var world = new FakeWorld { Territory = 134 };
        var farm = new FateFarm(world, () => now, () => [134], () => false, [7], checkMs: BookFateChecks.LookMs);
        farm.Start();
        Run(farm, BookFateChecks.LookMs - 1_000);
        Assert.False(farm.Finished);

        Run(farm, 2_000);
        Assert.Equal((true, FarmFailure.None), (farm.Finished, farm.Failure));
        Assert.Empty(world.ZoneTrips);
    }

    [Fact]
    public void ACheckFinishesABookFatePastItsQuietTime()
    {
        var world = new FakeWorld { Territory = 134, FateList = [Fate(7, 10)], CurrentFate = 7 };
        var farm = new FateFarm(world, () => now, () => [134], () => false, [7], checkMs: BookFateChecks.LookMs);
        farm.Start();
        Run(farm, BookFateChecks.LookMs * 2);
        Assert.False(farm.Finished);

        (world.FateList, world.CurrentFate) = ([], 0);
        Run(farm, BookFateChecks.LookMs + 1_000);
        Assert.True(farm.Finished);
    }

    [Fact]
    public void ChecksAreDueEveryTenMinutesAndTakeZonesInTurn()
    {
        var checks = new BookFateChecks();
        Assert.True(checks.Due(0));
        Assert.Equal(134u, checks.Next([134, 135, 136], 134));

        checks.Checked(0, 134);
        Assert.False(checks.Due(BookFateChecks.EveryMs - 1));
        Assert.True(checks.Due(BookFateChecks.EveryMs));
        Assert.Equal(135u, checks.Next([134, 135, 136], 134));
        Assert.Equal(136u, checks.Next([134, 135, 136], 136));
        Assert.Equal(134u, checks.Next([134], 134));

        checks.Checked(0, 136);
        Assert.Equal(134u, checks.Next([134, 135, 136], 200));
        Assert.Equal(134u, checks.Next([134, 135], 200));
    }

    [Fact]
    public void AHuntStepsAsideForABookFateAndHuntsOnAfterwards()
    {
        var world = new FakeWorld { Territory = 134 };
        var (hunts, stops, hunting, killed) = (0, 0, false, false);
        var hunt = new FateBreakHunt(
            () => now,
            () => { hunts++; hunting = true; return null; },
            () => hunting,
            () => { stops++; hunting = false; },
            () => killed,
            () => FateFarm.Up(world, [7]),
            fate => new FateFarm(world, () => now, () => [134], () => false, [fate], checkMs: 0));
        hunt.Start();
        Run(hunt, 2_000);
        Assert.Equal((1, 0), (hunts, stops));

        world.FateList = [Fate(7, 10)];
        world.CurrentFate = 7;
        Run(hunt, 2_000);
        Assert.Equal(1, stops);
        Assert.NotNull(hunt.Farm);

        (world.FateList, world.CurrentFate) = ([], 0);
        Run(hunt, 2_000);
        Assert.Null(hunt.Farm);
        Assert.Equal(2, hunts);

        (hunting, killed) = (false, true);
        Run(hunt, 2_000);
        Assert.True(hunt.Finished);
    }

    [Fact]
    public void AHuntStepsAsideOnlyOncePerFateAndReportsARefusal()
    {
        var world = new FakeWorld { Territory = 134, FateList = [Fate(7, 10, waiting: true)] };
        var stops = 0;
        var hunt = new FateBreakHunt(
            () => now,
            () => null,
            () => true,
            () => stops++,
            () => false,
            () => FateFarm.Up(world, [7]),
            fate => new FateFarm(world, () => now, () => [134], () => false, [fate], checkMs: 0));
        hunt.Start();
        Run(hunt, 130_000);
        Run(hunt, 5_000);
        Assert.Equal(1, stops);
        Assert.Null(hunt.Farm);

        var refused = new FateBreakHunt(() => now, () => "refused", () => false, () => { }, () => false, () => 0, _ => null!);
        refused.Start();
        Assert.Equal((true, false, "refused"), (refused.Finished, refused.Succeeded, refused.Error));
    }

    [Fact]
    public void ASkippedCheckKeepsTheClockAndALongCheckStillSucceeds()
    {
        var checks = new BookFateChecks();
        checks.Checked(0, 134);
        var world = new FakeWorld { Territory = 134 };
        StepAction Check() => checks.CheckAction("check", () => now, () => [134, 135], () => world.Territory, () => false,
            zone => new FateFarm(world, () => now, () => [zone], () => false, [7], checkMs: BookFateChecks.LookMs), _ => "failed", _ => null);

        now = 5 * 60_000;
        var runner = new StepRunner(() => now);
        runner.Start("round", [Check()], []);
        RunSteps(runner, 1_000);
        Assert.Null(runner.FailedAction);
        Assert.True(checks.Due(BookFateChecks.EveryMs));
        Assert.Equal(135u, checks.Next([134, 135], 134));

        now = BookFateChecks.EveryMs;
        world.Territory = 135;
        (world.FateList, world.CurrentFate) = ([Fate(7, 10)], 7);
        runner.Start("round", [Check()], []);
        RunSteps(runner, BookFateChecks.EveryMs + 60_000);
        Assert.True(runner.IsRunning);

        (world.FateList, world.CurrentFate) = ([], 0);
        RunSteps(runner, BookFateChecks.LookMs + 10_000);
        Assert.False(runner.IsRunning);
        Assert.Null(runner.FailedAction);
        Assert.False(checks.Due(now));
    }

    private sealed class FakeTravel : IWorldTravel
    {
        public uint World { get; set; } = 1;
        public uint Territory => 134;
        public List<uint> Visits = [];
        public HashSet<uint> Closed = [];
        public bool Refusing;
        public bool Travelling { get; set; }
        public bool TravelStopped { get; set; }
        public string? TravelError { get; set; }
        public int Stops;

        public string? Visit(uint world)
        {
            Visits.Add(world);
            if (Refusing)
            {
                return "no visits";
            }

            World = Closed.Contains(world) || Travelling || TravelStopped ? World : world;
            return null;
        }

        public void StopTravel() => Stops++;
    }

    private FateWorldTour Tour(FakeTravel travel, FakeWorld world, uint[] others, List<(uint World, uint Zone, bool Home)> looks, Func<bool>? done = null)
    {
        done ??= () => false;
        var tour = new FateWorldTour(travel, () => now, others, () => [135, 134], done,
            (zone, home) =>
            {
                looks.Add((travel.World, zone, home));
                return new FateFarm(world, () => now, () => [zone], done, [7], checkMs: 10_000);
            },
            () =>
            {
                looks.Add((travel.World, 0, true));
                return new FateFarm(world, () => now, () => [134, 135], done, [7]);
            });
        tour.Start();
        return tour;
    }

    private void Run(FateWorldTour tour, long ms)
    {
        for (long end = now + ms; now < end && !tour.Finished; now += 100)
        {
            tour.Update();
        }
    }

    [Fact]
    public void EveryZoneIsLookedAtBeforeEachHopAndTheStartingWorldComesLast()
    {
        var travel = new FakeTravel { Closed = [3] };
        List<(uint World, uint Zone, bool Home)> looks = [];
        Run(Tour(travel, new(), [2, 3, 4], looks), 120_000);

        Assert.Equal([(1u, 134u, true), (1u, 135u, true), (2u, 134u, false), (2u, 135u, false), (4u, 134u, false), (4u, 135u, false), (1u, 134u, true)], looks.Take(7));
        Assert.Equal([2u, 3u, 4u, 1u], travel.Visits.Take(4));
        Assert.DoesNotContain(3u, travel.Visits.Skip(4));
    }

    [Fact]
    public void AWorldComesNextOnlyInTheLastZone()
    {
        var tour = Tour(new(), new(), [2], []);
        Run(tour, 1_000);
        Assert.Equal((134u, false), (tour.Farm!.CurrentZone, tour.WorldComesNext));
        Run(tour, 11_000);
        Assert.Equal((135u, true), (tour.Farm!.CurrentZone, tour.WorldComesNext));

        var alone = Tour(new(), new(), [], []);
        Run(alone, 40_000);
        Assert.False(alone.WorldComesNext);
    }

    [Fact]
    public void TheTourGoesHomeOnceTheFatesAreDone()
    {
        var travel = new FakeTravel();
        var tour = Tour(travel, new(), [2, 3], [], () => dropped);
        Run(tour, 30_000);
        Assert.Equal(2u, travel.World);

        dropped = true;
        Run(tour, 10_000);
        Assert.Equal((true, 1u, null, null), (tour.Finished, travel.World, tour.Error, tour.FailedFarm));
    }

    [Fact]
    public void AHomeThatRefusesDoesntHoldTheRunUp()
    {
        var travel = new FakeTravel { Closed = [1] };
        var tour = Tour(travel, new(), [2], [], () => dropped);
        Run(tour, 30_000);
        dropped = true;
        Run(tour, 60_000);
        Assert.Equal((true, 2u), (tour.Finished, travel.World));
        Assert.Equal([2u, 1u, 1u, 1u], travel.Visits);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithoutVisitsTheFarmStaysOnItsWorld(bool refusing)
    {
        var travel = new FakeTravel { Refusing = refusing, Closed = [2, 3, 4, 5, 6] };
        List<(uint World, uint Zone, bool Home)> looks = [];
        var tour = Tour(travel, new(), [2, 3, 4, 5, 6], looks);
        Run(tour, 20 * 60_000);

        Assert.Equal([2u, 3u, 4u], travel.Visits);
        Assert.Equal([(1u, 134u, true), (1u, 135u, true), (1u, 0u, true)], looks);
        Assert.False(tour.Finished);
    }

    [Fact]
    public void ATransferIsWaitedOutAndStoppingItEndsTheStep()
    {
        var travel = new FakeTravel { Travelling = true };
        var tour = Tour(travel, new(), [2], []);
        Run(tour, 25 * 60_000);
        Assert.Equal((false, 2u, 1), (tour.Finished, tour.Visiting, travel.Visits.Count));

        travel.World = 0;
        travel.Travelling = false;
        Run(tour, 1_000);
        Assert.Equal((false, 2u), (tour.Finished, tour.Visiting));

        (travel.World, travel.TravelStopped, travel.TravelError) = (1, true, "stopped");
        Run(tour, 1_000);
        Assert.Equal((true, "stopped"), (tour.Finished, tour.Error));

        travel = new() { Travelling = true };
        tour = Tour(travel, new(), [2], []);
        Run(tour, 30_000);
        tour.Abort();
        Assert.Equal((true, 1), (tour.Finished, travel.Stops));
    }

    [Fact]
    public void AFailedFarmEndsTheTour()
    {
        var world = new FakeWorld();
        var tour = Tour(new(), world, [2], []);
        Run(tour, 1_000);
        world.Dead = true;
        Run(tour, 1_000);
        Assert.Equal((true, FarmFailure.Died), (tour.Finished, tour.FailedFarm!.Failure));
    }

    private void RunSteps(StepRunner runner, long ms)
    {
        for (long end = now + ms; now < end && runner.IsRunning; now += 100)
        {
            runner.Update();
        }
    }

    private void Run(FateBreakHunt hunt, long ms)
    {
        for (long end = now + ms; now < end && !hunt.Finished; now += 100)
        {
            hunt.Update();
        }
    }
}
