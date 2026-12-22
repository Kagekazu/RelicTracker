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
    // A beckon worked at 26.3 y and failed at 27.2 y (Someone's in the Doghouse).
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

    private Vector3? lastSpot;
    private long movedAt;
    private long lastBeckon = long.MinValue;
    private long lastTravel = long.MinValue;
    private long mobsSince = -1;
    private int beckons;
    private float lead = Lead;
    private bool walkingBack;
    private bool regroup;

    public string? Update(long now)
    {
        mobsSince = !world.LeveMobsNearby || world.InCombat ? -1 : mobsSince < 0 ? now : mobsSince;
        if (world.InCombat || (mobsSince >= 0 && now - mobsSince < MobsMs))
        {
            regroup = true;
            Halt();
            return null;
        }

        if (world.Follower is not { } follower)
        {
            if (lastSpot is { } seen && Vector3.Distance(world.PlayerPosition, seen) > Arrived)
            {
                return Walk(seen, true, now);
            }

            Halt();
            return null;
        }

        if (lastSpot is not { } last || Vector3.Distance(follower, last) > Moved)
        {
            if (lastSpot is not null)
            {
                (beckons, lead) = (0, Lead);
            }

            (lastSpot, movedAt) = (follower, now);
        }

        var gap = Vector3.Distance(world.PlayerPosition, follower);
        if (gap > lead + Slack)
        {
            return Walk(follower, true, now);
        }

        if (world.GuideGoal is not { } goal || Vector3.Distance(follower, goal) <= Arrived)
        {
            Halt();
            return null;
        }

        if (regroup && gap > ShortLead)
        {
            return Walk(follower, true, now);
        }

        regroup = false;
        if (walkingBack && world.Travelling && gap > lead)
        {
            return null;
        }

        var still = now - movedAt >= StillMs;
        var leading = world.Travelling && !walkingBack;
        if (gap < lead && (leading || still || gap < lead / 2) && Vector3.Distance(world.PlayerPosition, goal) > AtGoal)
        {
            return Walk(goal, false, now);
        }

        Halt();
        if (still && (lastBeckon == long.MinValue || now - lastBeckon >= BeckonMs))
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
