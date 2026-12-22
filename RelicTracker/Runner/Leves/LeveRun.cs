using System.Numerics;

namespace RelicTracker.Runner.Leves;

public interface ILeveWorld : IGuideWorld
{
    bool Held { get; }
    bool Guiding { get; }
    bool Complete { get; }
    bool Running { get; }
    bool Dead { get; }
    bool Mounted { get; }
    void Dismount();
    bool AtStart { get; }
    string? TravelToStart();
    string? TravelError { get; }
    bool TravelStopped { get; }
    void Initiate();
    string? StartFighting();
    void KeepFighting();
    void PauseFighting(bool pause);
    void StopFighting();
    bool ObjectWaiting { get; }
    bool ObjectInReach { get; }
    string? TravelToObject();
    void UseObject();
    bool ReturnOffered { get; }
    void AcceptReturn();
    IReadOnlyList<Vector3> GuardSpots { get; }
    string? TravelToSpot(Vector3 spot);
}

public enum LeveFailure { None, NotHeld, Travel, Start, Fighting, Died, Failed }

public sealed class LeveRun(ILeveWorld world, Func<long> clockMs, int retries, Action<string>? log = null) : IRun
{
    private const long TravelTimeoutMs = 10 * 60_000;
    private const long RetryTravelMs = 5_000;
    private const long StartTimeoutMs = 30_000;
    private const long ClickMs = 1_000;
    private const long FightCheckMs = 1_000;
    private const long ReturnTimeoutMs = 3 * 60_000;
    private const long RunTimeoutMs = 30 * 60_000;
    private const float SpotReach = 8f;
    private const long SpotQuietMs = 8_000;
    private const long LogMs = 10_000;

    private enum Phase { Travel, Start, Run, Return, Done }

    private Phase phase = Phase.Travel;
    private long phaseStarted;
    private long lastTravel = long.MinValue;
    private long lastClick = long.MinValue;
    private long lastFightCheck = long.MinValue;
    private long lastLog = long.MinValue;
    private bool travelStarted;
    private bool fighting;
    private bool paused;
    private bool succeeded;
    private int spot = -1;
    private long quietSince = -1;
    private LeveGuide? guide;

    public bool Finished => phase == Phase.Done;

    public LeveFailure Failure { get; private set; }

    public string? Detail { get; private set; }

    public int FailedAttempts { get; private set; }

    public void Start()
    {
        world.StopTravel();
        phaseStarted = clockMs();
    }

    public void Update()
    {
        if (Finished)
        {
            return;
        }

        var now = clockMs();
        if (world.Dead)
        {
            Fail(LeveFailure.Died, null);
            return;
        }

        switch (phase)
        {
            case Phase.Travel:
                if (world.Complete)
                {
                    succeeded = true;
                    Next(Phase.Return, now);
                }
                else if (world.Running)
                {
                    Next(Phase.Run, now);
                }
                else if (!world.Held)
                {
                    Fail(LeveFailure.NotHeld, null);
                }
                else if (world.AtStart && !world.Travelling)
                {
                    Next(Phase.Start, now);
                }
                else if (world.TravelStopped || now - phaseStarted > TravelTimeoutMs)
                {
                    Fail(LeveFailure.Travel, world.TravelError);
                }
                else if (world is { Travelling: false, InCombat: true })
                {
                    travelStarted = false;
                }
                else if (!world.Travelling)
                {
                    if (travelStarted)
                    {
                        Fail(LeveFailure.Travel, world.TravelError);
                        break;
                    }

                    travelStarted = true;
                    if (world.TravelToStart() is { } error)
                    {
                        Fail(LeveFailure.Travel, error);
                    }
                }

                break;
            case Phase.Start:
                if (world.Running)
                {
                    guide = null;
                    Next(Phase.Run, now);
                }
                else if (now - phaseStarted > StartTimeoutMs)
                {
                    Fail(LeveFailure.Start, null);
                }
                else if (Due(ref lastClick, now, ClickMs))
                {
                    if (world.Mounted)
                    {
                        world.Dismount();
                    }
                    else
                    {
                        world.Initiate();
                    }
                }

                break;
            case Phase.Run:
                Run(now);
                break;
            // A finished or failed leve keeps its director until the ride back is answered or refused.
            case Phase.Return:
                if (!world.Running)
                {
                    if (succeeded)
                    {
                        phase = Phase.Done;
                    }
                    else if (FailedAttempts > retries)
                    {
                        Fail(LeveFailure.Failed, null);
                    }
                    else
                    {
                        Next(Phase.Travel, now);
                        travelStarted = false;
                    }
                }
                else if (now - phaseStarted > ReturnTimeoutMs)
                {
                    Fail(LeveFailure.Failed, null);
                }
                else if (world.ReturnOffered && Due(ref lastClick, now, ClickMs))
                {
                    world.AcceptReturn();
                }

                break;
        }
    }

    public void Abort() => Stop(Phase.Done);

    private void Run(long now)
    {
        if (world.Complete || !world.Running || world.ReturnOffered || now - phaseStarted > RunTimeoutMs)
        {
            succeeded = world.Complete;
            FailedAttempts += succeeded ? 0 : 1;
            log?.Invoke($"ended, succeeded {succeeded}, failed attempts {FailedAttempts}");
            Stop(Phase.Return);
            phaseStarted = now;
            return;
        }

        if (world.TravelError is { } lost)
        {
            if (!world.InCombat)
            {
                Fail(LeveFailure.Travel, lost);
                return;
            }

            world.StopTravel();
        }

        if (!fighting)
        {
            if (world.StartFighting() is { } error)
            {
                Fail(LeveFailure.Fighting, error);
                return;
            }

            (fighting, paused) = (true, false);
        }

        // Boss Mod can't tell that MappingTheRealm is walking and would steer against it.
        if ((world.Travelling || world is { Guiding: true, InCombat: false, LeveMobsNearby: false }) != paused)
        {
            paused = !paused;
            world.PauseFighting(paused);
        }

        if (log is not null && Due(ref lastLog, now, LogMs))
        {
            log($"combat {world.InCombat}, mounted {world.Mounted}, travelling {world.Travelling}, object {world.ObjectWaiting}, areas {world.GuardSpots.Count}, leve mobs nearby {world.LeveMobsNearby}, at {world.PlayerPosition}");
        }

        if (!paused && Due(ref lastFightCheck, now, FightCheckMs))
        {
            world.KeepFighting();
        }

        if (world.Mounted && !world.Travelling)
        {
            if (Due(ref lastClick, now, ClickMs))
            {
                world.Dismount();
            }

            return;
        }

        if (world.Guiding)
        {
            guide ??= new(world, log);
            if (guide.Update(now) is { } blocked)
            {
                Fail(LeveFailure.Travel, blocked);
            }

            return;
        }

        if (world.GuardSpots.Count > 0 && !world.ObjectWaiting)
        {
            Guard(now);
            return;
        }

        // Boss Mod walks to the mobs itself, so the route only runs between fights.
        if (world.InCombat || !world.ObjectWaiting)
        {
            if (world.Travelling)
            {
                world.StopTravel();
            }
        }
        else if (world.ObjectInReach)
        {
            if (world.Travelling)
            {
                world.StopTravel();
            }
            else if (Due(ref lastClick, now, ClickMs))
            {
                world.UseObject();
            }
        }
        else if (!world.Travelling && Due(ref lastTravel, now, RetryTravelMs) && world.TravelToObject() is { } error)
        {
            Fail(LeveFailure.Travel, error);
        }
    }

    private void Guard(long now)
    {
        var spots = world.GuardSpots;
        if (world.InCombat || world.LeveMobsNearby)
        {
            quietSince = -1;
            if (world.Travelling)
            {
                world.StopTravel();
            }

            return;
        }

        if (spot < 0 || spot >= spots.Count)
        {
            spot = Enumerable.Range(0, spots.Count).MinBy(index => Vector3.Distance(world.PlayerPosition, spots[index]));
        }

        if (Vector3.Distance(world.PlayerPosition, spots[spot]) > SpotReach)
        {
            quietSince = -1;
            if (!world.Travelling && Due(ref lastTravel, now, RetryTravelMs) && world.TravelToSpot(spots[spot]) is { } error)
            {
                Fail(LeveFailure.Travel, error);
            }

            return;
        }

        if (world.Travelling)
        {
            world.StopTravel();
        }

        quietSince = quietSince < 0 ? now : quietSince;
        if (now - quietSince >= SpotQuietMs)
        {
            (spot, quietSince) = ((spot + 1) % spots.Count, -1);
        }
    }

    private static bool Due(ref long last, long now, long everyMs)
    {
        if (last != long.MinValue && now - last < everyMs)
        {
            return false;
        }

        last = now;
        return true;
    }

    private void Next(Phase next, long now)
    {
        log?.Invoke($"{phase} -> {next}");
        world.StopTravel();
        phase = next;
        phaseStarted = now;
    }

    private void Stop(Phase next)
    {
        if (fighting)
        {
            fighting = false;
            world.StopFighting();
        }

        if (world.Travelling)
        {
            world.StopTravel();
        }

        phase = next;
    }

    private void Fail(LeveFailure failure, string? detail)
    {
        Failure = failure;
        Detail = detail;
        log?.Invoke($"stopped in {phase}: {failure} {detail}");
        Stop(Phase.Done);
    }
}
