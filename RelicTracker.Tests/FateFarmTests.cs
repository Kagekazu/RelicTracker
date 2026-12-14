using System.Numerics;
using RelicTracker.Runner.Fates;
using Xunit;

namespace RelicTracker.Tests;

public class FateFarmTests
{
    private long now;

    private static FateInfo Fate(ushort id, float x, int level = 40, long left = 600, int progress = 0, bool escort = false) =>
        new(id, new(x, 0, 0), 20, level, left, progress, escort);

    private sealed class FakeWorld : IFateWorld
    {
        public uint Territory { get; set; } = 134;
        public Vector3 PlayerPosition { get; set; }
        public int PlayerLevel { get; set; } = 50;
        public bool Dead { get; set; }
        public bool InCombat { get; set; }
        public bool BoundByDuty { get; set; }
        public List<FateInfo> FateList = [];
        public IReadOnlyList<FateInfo> Fates => FateList;
        public ushort CurrentFate { get; set; }
        public bool Travelling { get; set; }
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

        public string? TravelToFate(uint territory, Vector3 position, float radius)
        {
            FateTrips.Add(position);
            Radii.Add(radius);
            Travelling = true;
            return null;
        }

        public void StopTravel() => Travelling = false;
        public bool Mounted { get; set; }
        public int Dismounts;
        public void Dismount() => Dismounts++;
        public string? TravelError => null;
        public string? StartFighting() { Starts++; return null; }
        public int Keeps;
        public void KeepFighting() => Keeps++;
        public void StopFighting() => Stops++;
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
    }

    [Fact]
    public void TravelsFightsAndStopsWhenTheDropIsIn()
    {
        var world = new FakeWorld { Territory = 1, FateList = [Fate(7, 100)] };
        var dropped = false;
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
    public void AZoneThatCantBeReachedFailsAfterAFewTries()
    {
        var world = new StuckWorld { Territory = 1 };
        var farm = new FateFarm(world, () => now, () => [134], () => false);
        farm.Start();

        Run(farm, 60_000);

        Assert.Equal(FarmFailure.Travel, farm.Failure);
        Assert.Equal(3, world.ZoneTrips.Count);
    }

    private sealed class StuckWorld : IFateWorld
    {
        public uint Territory { get; set; }
        public Vector3 PlayerPosition => Vector3.Zero;
        public int PlayerLevel => 50;
        public bool Dead => false;
        public bool InCombat => false;
        public bool BoundByDuty => false;
        public IReadOnlyList<FateInfo> Fates => [];
        public ushort CurrentFate => 0;
        public bool Travelling => false;
        public string? TravelError => "no route";
        public List<uint> ZoneTrips = [];
        public string? TravelToZone(uint territory) { ZoneTrips.Add(territory); return null; }
        public string? TravelToFate(uint territory, Vector3 position, float radius) => null;
        public void StopTravel() { }
        public bool Mounted => false;
        public void Dismount() { }
        public string? StartFighting() => null;
        public void KeepFighting() { }
        public void StopFighting() { }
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
        Assert.Equal((1, 2), (world.Stops, farm.ZonesLeft));
        Assert.Equal([136u], world.ZoneTrips);

        left.Clear();
        Run(farm, 2_000);
        Assert.Equal((true, FarmFailure.None), (farm.Finished, farm.Failure));
    }
}
