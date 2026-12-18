using System.Numerics;

namespace RelicTracker.Runner.Leves;

public interface IGuideWorld
{
    Vector3 PlayerPosition { get; }
    bool InCombat { get; }
    bool LeveMobsNearby { get; }
    bool Travelling { get; }
    void StopTravel();
    Vector3? Follower { get; }
    Vector3? GuideGoal { get; }
    string? WalkTo(Vector3 spot);
    void Beckon();
}

public sealed class LeveGuide(IGuideWorld world, Action<string>? log = null)
{
    // Someone's in the Doghouse: a beckon worked at 26.3 y and failed at 27.2 y, and the follower walks to where it was given.
    private const float Lead = 16f;
    private const float ShortLead = 6f;
    private const float Slack = 8f;
    private const float Arrived = 5f;
    private const float AtGoal = 2f;
    private const float Moved = 0.3f;
    private const long StillMs = 1_500;
    private const long BeckonMs = 3_000;
    private const long RetryTravelMs = 5_000;
    private const long MobsMs = 15_000;
    private const int BeckonsBeforeCloser = 3;

    private Vector3 lastSpot;
    private long movedAt = long.MinValue;
    private long lastBeckon = long.MinValue;
    private long lastTravel = long.MinValue;
    private long mobsSince = -1;
    private int beckons;
    private float lead = Lead;
    private bool walkingBack;

    public string? Update(long now)
    {
        if (world.Follower is not { } follower || world.GuideGoal is not { } goal)
        {
            Halt();
            return null;
        }

        if (movedAt == long.MinValue || Vector3.Distance(follower, lastSpot) > Moved)
        {
            if (movedAt != long.MinValue)
            {
                (beckons, lead) = (0, Lead);
            }

            (lastSpot, movedAt) = (follower, now);
        }

        mobsSince = !world.LeveMobsNearby || world.InCombat ? -1 : mobsSince < 0 ? now : mobsSince;
        if (world.InCombat || (mobsSince >= 0 && now - mobsSince < MobsMs) || Vector3.Distance(follower, goal) <= Arrived)
        {
            Halt();
            return null;
        }

        var gap = Vector3.Distance(world.PlayerPosition, follower);
        if (gap > lead + Slack)
        {
            return Walk(follower, true, now);
        }

        if (walkingBack && world.Travelling && gap > lead)
        {
            return null;
        }

        if (gap < lead && Vector3.Distance(world.PlayerPosition, goal) > AtGoal)
        {
            return Walk(goal, false, now);
        }

        Halt();
        if (now - movedAt >= StillMs && (lastBeckon == long.MinValue || now - lastBeckon >= BeckonMs))
        {
            lastBeckon = now;
            if (++beckons > BeckonsBeforeCloser)
            {
                (beckons, lead) = (0, ShortLead);
            }

            log?.Invoke($"beckoning from {gap:0.0} y, {Vector3.Distance(follower, goal):0.0} y to go");
            world.Beckon();
        }

        return null;
    }

    private string? Walk(Vector3 spot, bool back, long now)
    {
        if (world.Travelling && back == walkingBack)
        {
            return null;
        }

        if (back == walkingBack && lastTravel != long.MinValue && now - lastTravel < RetryTravelMs)
        {
            return null;
        }

        (walkingBack, lastTravel) = (back, now);
        return world.WalkTo(spot);
    }

    private void Halt()
    {
        lastTravel = long.MinValue;
        if (world.Travelling)
        {
            world.StopTravel();
        }
    }
}
