using System.Numerics;
using RelicTracker.Runner.Leves;
using Xunit;

namespace RelicTracker.Tests;

public class LeveGuideTests
{
    private const float Reach = 26.3f;

    private sealed class FakeGuide : IGuideWorld
    {
        public Vector3 Hound = new(0, 0, 0);
        public Vector3 HoundTo = new(0, 0, 0);
        public Vector3 WalkingTo;
        public float WorksWithin = Reach;
        public int Beckons, TooFar, Walks;
        public bool HoundVisible = true;

        public Vector3 PlayerPosition { get; set; } = new(3, 0, 0);
        public bool InCombat { get; set; }
        public bool LeveMobsNearby { get; set; }
        public bool Travelling { get; set; }
        public Vector3? Follower => HoundVisible ? Hound : null;
        public Vector3? GuideGoal { get; set; } = new(100, 0, 0);

        public void StopTravel() => Travelling = false;

        public string? WalkTo(Vector3 spot)
        {
            Walks++;
            (WalkingTo, Travelling) = (spot, true);
            return null;
        }

        public void Beckon()
        {
            Beckons++;
            if (Vector3.Distance(PlayerPosition, Hound) > WorksWithin)
            {
                TooFar++;
                return;
            }

            HoundTo = PlayerPosition;
        }

        public void Tick(float seconds)
        {
            if (Travelling)
            {
                PlayerPosition = Towards(PlayerPosition, WalkingTo, 6 * seconds);
                Travelling = PlayerPosition != WalkingTo;
            }

            Hound = Towards(Hound, HoundTo, 3 * seconds);
        }

        private static Vector3 Towards(Vector3 from, Vector3 to, float step) =>
            Vector3.Distance(from, to) <= step ? to : from + (Vector3.Normalize(to - from) * step);
    }

    private readonly FakeGuide world = new();
    private long now;

    private void Run(int seconds, Func<bool>? until = null)
    {
        var guide = new LeveGuide(world);
        for (var tick = 0; tick < seconds * 10 && until?.Invoke() != true; tick++)
        {
            Assert.Null(guide.Update(now));
            world.Tick(0.1f);
            now += 100;
        }
    }

    private bool Arrived => Vector3.Distance(world.Hound, new(100, 0, 0)) <= 5;

    [Fact]
    public void TheFollowerIsLedToTheGoalInOneGo()
    {
        Run(180, () => Arrived);
        Assert.True(Arrived);
        Assert.Equal(0, world.TooFar);
        Assert.InRange(world.Beckons, 4, 12);
        Assert.InRange(world.Walks, 4, 30);
    }

    [Fact]
    public void NothingHappensDuringAFight()
    {
        world.InCombat = world.Travelling = true;
        Run(30);
        Assert.False(world.Travelling);
        Assert.Equal(0, world.Beckons);
    }

    [Fact]
    public void MobsThatNeverAttackOnlyHoldItUpForAWhile()
    {
        world.LeveMobsNearby = true;
        Run(10);
        Assert.Equal(0, world.Beckons);
        Run(40);
        Assert.NotEqual(0, world.Beckons);
    }

    [Fact]
    public void AFollowerLeftBehindIsFetched()
    {
        world.PlayerPosition = new(60, 0, 0);
        Run(180, () => Arrived);
        Assert.True(Arrived);
        Assert.Equal(0, world.TooFar);
    }

    [Fact]
    public void BeckonsThatDontWorkAreTriedFromCloser()
    {
        world.WorksWithin = 10;
        Run(400, () => Arrived);
        Assert.True(Arrived);
    }

    [Fact]
    public void AFollowerAtTheGoalIsLeftThere()
    {
        world.Hound = world.HoundTo = new(97, 0, 0);
        Run(20);
        Assert.Equal(0, world.Beckons);
        Assert.False(world.Travelling);
    }

    [Fact]
    public void AFightThatEndsBehindTheFollowerDoesntLeadItBack()
    {
        var guide = new LeveGuide(world);
        world.Hound = world.HoundTo = new(40, 0, 0);
        world.PlayerPosition = new(24, 0, 0);
        world.InCombat = true;
        Assert.Null(guide.Update(now));
        world.InCombat = false;
        for (var tick = 0; tick < 1_800 && !Arrived; tick++)
        {
            now += 100;
            Assert.Null(guide.Update(now));
            world.Tick(0.1f);
            Assert.True(world.Hound.X >= 40);
        }

        Assert.True(Arrived);
    }

    [Fact]
    public void AFollowerOutOfSightIsLookedForWhereItWasLastSeen()
    {
        var guide = new LeveGuide(world);
        world.Hound = new(5, 0, 0);
        world.GuideGoal = null;
        Assert.Null(guide.Update(0));
        Assert.False(world.Travelling);
        world.HoundVisible = false;
        world.PlayerPosition = new(90, 0, 0);
        Assert.Null(guide.Update(100));
        Assert.Equal((true, new Vector3(5, 0, 0)), (world.Travelling, world.WalkingTo));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NothingHappensWithoutAFollowerOrAGoal(bool visible)
    {
        world.HoundVisible = visible;
        world.GuideGoal = visible ? null : world.GuideGoal;
        Run(20);
        Assert.Equal(0, world.Beckons);
        Assert.False(world.Travelling);
    }
}
