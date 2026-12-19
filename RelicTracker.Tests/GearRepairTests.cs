using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class GearRepairTests
{
    private sealed class FakeGear : IGearWorld
    {
        public float LowestCondition { get; set; } = 45;
        public bool InCombat { get; set; }
        public bool Busy => false;
        public bool InConversation => false;
        public bool WindowOpen { get; set; }
        public bool CanSelfRepair = true, CanTravel = true, NpcWorks = true;
        public int Steps, StepsOnTheWay, Trips, TripStops;
        private int travelTicks;

        public void RepairStep(bool atNpc)
        {
            Steps++;
            StepsOnTheWay += travelTicks > 0 ? 1 : 0;
            if (!WindowOpen)
            {
                WindowOpen = true;
            }
            else if (atNpc ? NpcWorks : CanSelfRepair)
            {
                LowestCondition = 100;
            }
        }

        public void CloseWindow() => WindowOpen = false;

        public bool StartTrip()
        {
            Trips++;
            travelTicks = 50;
            return CanTravel;
        }

        public bool Travelling => travelTicks > 0 && travelTicks-- > 0;

        public bool TripFailed { get; init; }

        public void StopTrip() => TripStops++;
    }

    private long now;

    private GearRepair Repair(FakeGear gear, int percent = 50) => new(gear, () => now, () => percent);

    private void Finish(GearRepair repair)
    {
        for (var tick = 0; tick < 10_000 && repair.Update(); tick++)
        {
            now += 100;
        }

        Assert.False(repair.Update());
    }

    [Theory]
    [InlineData(51, 50, false)]
    [InlineData(50, 50, true)]
    [InlineData(10, 0, false)]
    public void StartsAtTheChosenPercentAndNeverAtZero(float condition, int percent, bool needed) =>
        Assert.Equal(needed, Repair(new() { LowestCondition = condition }, percent).Needed);

    [Fact]
    public void RepairsByHandAndClosesTheWindow()
    {
        var gear = new FakeGear();
        Finish(Repair(gear));
        Assert.Equal((100f, false, 0), (gear.LowestCondition, gear.WindowOpen, gear.Trips));
    }

    [Fact]
    public void GoesToAnNpcWhenThePlayerCantRepair()
    {
        var gear = new FakeGear { CanSelfRepair = false };
        Finish(Repair(gear));
        Assert.Equal((100f, false, 1, 0), (gear.LowestCondition, gear.WindowOpen, gear.Trips, gear.StepsOnTheWay));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void ARepairThatCantBeDoneIsLeftForHalfAnHour(bool canTravel, int tripStops)
    {
        var gear = new FakeGear { CanSelfRepair = false, CanTravel = canTravel, NpcWorks = false };
        var repair = Repair(gear);
        Finish(repair);
        Assert.Equal((tripStops, false), (gear.TripStops, gear.WindowOpen));
        Assert.False(repair.Needed);
        now += 30 * 60_000;
        Assert.True(repair.Needed);
    }

    [Fact]
    public void AFailedTripIsGivenUpAtOnce()
    {
        var gear = new FakeGear { CanSelfRepair = false, TripFailed = true };
        var repair = Repair(gear);
        Finish(repair);
        Assert.Equal((1, 1, false), (gear.Trips, gear.TripStops, repair.Needed));
        Assert.InRange(now, 20_000, 25_000);
    }

    [Fact]
    public void WaitsOutCombatAndCancelsCleanly()
    {
        var gear = new FakeGear { InCombat = true };
        var repair = Repair(gear);
        Assert.False(repair.Update());
        gear.InCombat = false;
        Assert.True(repair.Update());
        repair.Cancel();
        Assert.False(gear.WindowOpen);
        Assert.Equal(1, gear.Steps);
    }
}
