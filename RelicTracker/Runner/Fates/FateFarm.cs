using System.Numerics;

namespace RelicTracker.Runner.Fates;

public readonly record struct FateInfo(ushort Id, Vector3 Position, float Radius, int Level, long SecondsLeft, int Progress, bool Escort);

public interface IFateWorld
{
    uint Territory { get; }
    Vector3 PlayerPosition { get; }
    int PlayerLevel { get; }
    bool Dead { get; }
    bool InCombat { get; }
    bool BoundByDuty { get; }
    IReadOnlyList<FateInfo> Fates { get; }
    ushort CurrentFate { get; }
    string? TravelToZone(uint territory);
    string? TravelToFate(uint territory, Vector3 position, float radius);
    bool Travelling { get; }
    string? TravelError { get; }
    void StopTravel();
    bool Mounted { get; }
    void Dismount();
    string? StartFighting();
    void KeepFighting();
    void StopFighting();
}

public enum FarmFailure { None, Died, Duty, Travel, Fighting }

// Farms FATEs in the zones that still have something to drop; Reliquary's Boss Mod preset fights.
// `only`, when given, limits the farm to those FATEs (Trials of the Braves books name exact FATEs).
public sealed class FateFarm(IFateWorld world, Func<long> clockMs, Func<IReadOnlyList<uint>> zones, Func<bool>? done = null, IReadOnlyCollection<ushort>? only = null) : IRun
{
    public const int MinSecondsLeft = 120;
    public const int MaxProgress = 70;
    private const long ZoneQuietMs = 60_000;
    private const long BookQuietMs = 5 * 60_000;
    private const long TravelTimeoutMs = 10 * 60_000;
    private const long RetryTravelMs = 5_000;
    private const long StopTravelMs = 1_000;
    private const long DoneCheckMs = 1_000;
    private const long DismountMs = 1_000;
    public const int BookFatesPerZone = 4;
    private const int TravelAttempts = 3;
    private const float Middle = 5f;

    private enum Phase { Zone, Pick, ToFate, Fight, Done }

    private Phase phase = Phase.Zone;
    private IReadOnlyList<uint> order = [];
    private IReadOnlyList<uint> left = [];
    private long phaseStarted;
    private long quietSince = -1;
    private ushort target;
    private ushort middleBlocked;
    private bool fighting;
    private int fatesInZone;
    private int travelAttempts;
    private long lastTravel = long.MinValue;
    private long lastDoneCheck = long.MinValue;
    private bool isDone;
    private long lastFightCheck;
    private long lastDismount;

    public bool Finished => phase == Phase.Done;

    public FarmFailure Failure { get; private set; }

    public string? Detail { get; private set; }

    public uint CurrentZone { get; private set; }

    public int ZonesLeft => left.Count;

    public void Start()
    {
        phaseStarted = clockMs();
        order = left = zones();
        CurrentZone = left.Contains(world.Territory) ? world.Territory : left.FirstOrDefault();
    }

    public static FateInfo? Pick(IReadOnlyList<FateInfo> fates, Vector3 from, int playerLevel, IReadOnlyCollection<ushort>? only = null) =>
        fates.Where(fate => !fate.Escort && (only is null || only.Contains(fate.Id)) && fate.Level <= playerLevel && fate.SecondsLeft >= MinSecondsLeft && fate.Progress < MaxProgress)
            .OrderBy(fate => Vector3.Distance(from, fate.Position))
            .Cast<FateInfo?>()
            .FirstOrDefault();

    public void Update()
    {
        if (Finished)
        {
            return;
        }

        var clock = clockMs();
        if (lastDoneCheck == long.MinValue || clock - lastDoneCheck >= DoneCheckMs)
        {
            lastDoneCheck = clock;
            left = zones();
            isDone = done?.Invoke() ?? left.Count == 0;
        }

        if (isDone)
        {
            // What follows (gear changes, travel) is refused in combat.
            if (!world.InCombat || world.Dead)
            {
                Stop(Phase.Done);
                return;
            }

            FightOff(clock);
            return;
        }

        if (world.Dead)
        {
            Fail(FarmFailure.Died, null);
            return;
        }

        if (world.BoundByDuty)
        {
            Fail(FarmFailure.Duty, null);
            return;
        }

        var now = clockMs();
        if (left.Count > 0 && !left.Contains(CurrentZone))
        {
            if (world.Travelling)
            {
                // MappingTheRealm refuses a new route until the stopped one has ended.
                world.StopTravel();
                lastTravel = now - RetryTravelMs + StopTravelMs;
            }

            NextZone(now);
        }

        switch (phase)
        {
            case Phase.Zone:
                if (world.Territory == CurrentZone && !world.Travelling)
                {
                    travelAttempts = 0;
                    fatesInZone = 0;
                    Next(Phase.Pick, now);
                }
                else if (now - phaseStarted > TravelTimeoutMs)
                {
                    world.StopTravel();
                    Fail(FarmFailure.Travel, null);
                }
                else if (!world.Travelling && world.InCombat)
                {
                    FightOff(now);
                }
                else if (!world.Travelling && (lastTravel == long.MinValue || now - lastTravel >= RetryTravelMs))
                {
                    StopFight();
                    if (++travelAttempts > TravelAttempts)
                    {
                        Fail(FarmFailure.Travel, world.TravelError);
                        break;
                    }

                    lastTravel = now;
                    if (world.TravelToZone(CurrentZone) is { } error)
                    {
                        Fail(FarmFailure.Travel, error);
                    }
                }

                break;
            case Phase.Pick:
                if (world.CurrentFate != 0 && (only is null || only.Contains(world.CurrentFate)) && world.Fates.Any(fate => fate.Id == world.CurrentFate && !fate.Escort))
                {
                    target = world.CurrentFate;
                    Next(Phase.ToFate, now);
                    break;
                }

                if (Pick(world.Fates, world.PlayerPosition, world.PlayerLevel, only) is { } fate)
                {
                    quietSince = -1;
                    target = fate.Id;
                    var inside = fate.Radius / 2;
                    if (world.TravelToFate(CurrentZone, fate.Position, fate.Id == middleBlocked ? inside : Math.Min(Middle, inside)) is { } error)
                    {
                        Fail(FarmFailure.Travel, error);
                        break;
                    }

                    Next(Phase.ToFate, now);
                    break;
                }

                quietSince = quietSince < 0 ? now : quietSince;
                if (left.Count > 1 && now - quietSince > (only is null ? ZoneQuietMs : BookQuietMs))
                {
                    NextZone(now);
                }

                break;
            case Phase.ToFate:
                // The FATE counts as joined while still flying over it, where nothing can fight.
                if (world.CurrentFate == target && !world.Mounted)
                {
                    world.StopTravel();
                    Fight(now);
                }
                else if (world.Fates.All(fate => fate.Id != target))
                {
                    world.StopTravel();
                    Next(Phase.Pick, now);
                }
                else if (world.CurrentFate == target)
                {
                    if (!world.Travelling)
                    {
                        Dismount(now);
                    }
                }
                else if (!world.Travelling && now - phaseStarted > 5_000)
                {
                    middleBlocked = target;
                    Next(Phase.Pick, now);
                }

                break;
            case Phase.Fight:
                if (world.Fates.All(fate => fate.Id != target) || world.CurrentFate != target)
                {
                    StopFight();
                    if (only is not null && left.Count > 1 && ++fatesInZone >= BookFatesPerZone)
                    {
                        NextZone(now);
                        break;
                    }

                    Next(Phase.Pick, now);
                }
                else
                {
                    KeepFighting(now);
                }

                break;
        }
    }

    public void Abort() => Stop(Phase.Done);

    private void Fight(long now)
    {
        if (Engage())
        {
            Next(Phase.Fight, now);
        }
    }

    private bool Engage()
    {
        if (!fighting && world.StartFighting() is { } error)
        {
            Fail(FarmFailure.Fighting, error);
            return false;
        }

        fighting = true;
        return true;
    }

    private void FightOff(long now)
    {
        if (world.Travelling)
        {
            world.StopTravel();
        }
        else if (world.Mounted)
        {
            Dismount(now);
        }
        else if (Engage())
        {
            KeepFighting(now);
        }
    }

    private void KeepFighting(long now)
    {
        if (now - lastFightCheck >= DoneCheckMs)
        {
            lastFightCheck = now;
            world.KeepFighting();
        }
    }

    private void Dismount(long now)
    {
        if (now - lastDismount >= DismountMs)
        {
            lastDismount = now;
            world.Dismount();
        }
    }

    private void StopFight()
    {
        if (fighting)
        {
            fighting = false;
            world.StopFighting();
        }
    }

    private void NextZone(long now)
    {
        CurrentZone = order.SkipWhile(zone => zone != CurrentZone).Skip(1).Concat(order).FirstOrDefault(left.Contains, left[0]);
        quietSince = -1;
        Next(Phase.Zone, now);
    }

    private void Next(Phase next, long now)
    {
        phase = next;
        phaseStarted = now;
    }

    private void Stop(Phase next)
    {
        StopFight();
        if (world.Travelling)
        {
            world.StopTravel();
        }

        phase = next;
    }

    private void Fail(FarmFailure failure, string? detail)
    {
        Failure = failure;
        Detail = detail;
        Stop(Phase.Done);
    }
}
