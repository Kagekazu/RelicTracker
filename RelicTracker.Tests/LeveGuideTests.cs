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
        public int Beckons, TooFar;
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
