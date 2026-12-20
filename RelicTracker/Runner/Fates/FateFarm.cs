using System.Numerics;

namespace RelicTracker.Runner.Fates;

public readonly record struct FateInfo(ushort Id, Vector3 Position, float Radius, int Level, long SecondsLeft, int Progress, bool Escort, bool Waiting = false, bool Boss = false)
{
    public bool Avoid => Escort || Boss;
}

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
    string? TravelToFate(uint territory, Vector3 position, float radius, bool includeHeight);
    bool Travelling { get; }
    bool TravelPausing { get; }
    string? TravelError { get; }
    bool TravelStopped { get; }
    void StopTravel();
    bool Mounted { get; }
    void Dismount();
    string? StartFighting();
    string? StartFate(ushort fate);
    void KeepFighting();
    void StopFighting();
    void ClearTarget();
    bool Repairing();
    void StopRepair();
}

public enum FarmActivity { ToZone, FightingOff, Repairing, Waiting, Starting, ToFate, Fighting }

public enum FateSkip { BossOrEscort, TooHigh, AlmostOver, GaveUp }

public enum FarmFailure { None, Died, Duty, Travel, Fighting }

public sealed class FateFarm(IFateWorld world, Func<long> clockMs, Func<IReadOnlyList<uint>> zones, Func<bool>? done = null, IReadOnlyCollection<ushort>? only = null,
    Func<FateInfo, bool>? filler = null, Action<string>? log = null, long? checkMs = null) : IRun
{
    public const int MinSecondsLeft = 120;
    public const int MaxProgress = 70;
    private const long ZoneQuietMs = 60_000;
    public const long BookQuietMs = 5 * 60_000;
    private const long TravelTimeoutMs = 10 * 60_000;
    private const long DoneCheckMs = 1_000;
    private const long StalledMs = 2 * 60_000;
    private const long LongFateMs = 5 * 60_000;
    private const int MaxExits = 3;
    private const long DismountMs = 1_000;
    public const int BookFatesPerZone = 4;
    private const float Middle = 5f;
    private const long StartTimeoutMs = 2 * 60_000;
    private const long StartStepMs = 1_000;

    private enum Phase { Zone, Pick, StartFate, ToFate, Fight, Done }

    private Phase phase = Phase.Zone;
    private IReadOnlyList<uint> order = [];
    private long phaseStarted;
    private long quietSince = -1;
    private ushort target;
    private ushort middleBlocked;
    private readonly HashSet<ushort> skipped = [];
    private ushort fought;
    private long foughtSince;
    private int progress;
    private long progressedAt;
    private int exits;
    private bool fighting;
    private bool repairing;
    private int fatesInZone;
    private bool travelStarted;
    private long lastDoneCheck = long.MinValue;
    private bool isDone;
    private bool checkOver;
    private long lastFightCheck;
    private long lastDismount;
    private long lastStartStep;
    private ushort leftAlone;

    public bool Finished => phase == Phase.Done;

    public FarmFailure Failure { get; private set; }

    public string? Detail { get; private set; }

    public uint CurrentZone { get; private set; }

    public ushort CurrentFate => phase is Phase.StartFate or Phase.ToFate or Phase.Fight ? target : (ushort)0;

    public FarmActivity Activity => phase switch
    {
        _ when fighting && phase is not Phase.Fight => FarmActivity.FightingOff,
        Phase.Zone => FarmActivity.ToZone,
        Phase.StartFate => FarmActivity.Starting,
        Phase.ToFate => FarmActivity.ToFate,
        Phase.Fight => FarmActivity.Fighting,
        _ => repairing ? FarmActivity.Repairing : FarmActivity.Waiting,
    };

    public (ushort Fate, FateSkip Why)? LeftAlone => phase != Phase.Pick ? null
        : world.Fates.Where(fate => only is null || only.Contains(fate.Id))
            .OrderBy(fate => Vector3.Distance(world.PlayerPosition, fate.Position))
            .Select(fate => WhyLeftAlone(fate) is { } why ? (fate.Id, why) : ((ushort, FateSkip)?)null)
            .FirstOrDefault(skip => skip is not null);

    public long? MsUntilNextZone => phase != Phase.Pick || quietSince < 0 || !CanLeave ? null
        : Math.Max(0, QuietMs - (clockMs() - quietSince));

    private long QuietMs => checkMs ?? (only is null ? ZoneQuietMs : BookQuietMs);

    private bool CanLeave => checkMs is not null || ZonesLeft.Count > 1;

    public IReadOnlyList<uint> ZonesLeft { get; private set; } = [];

    public void Start()
    {
        world.StopTravel();
        phaseStarted = clockMs();
        order = ZonesLeft = zones();
        CurrentZone = ZonesLeft.Contains(world.Territory) ? world.Territory : ZonesLeft.FirstOrDefault();
    }

    public static ushort Up(IFateWorld world, IReadOnlyCollection<ushort> only) =>
        Pick(world.Fates, world.PlayerPosition, world.PlayerLevel, only)?.Id
        ?? world.Fates.FirstOrDefault(fate => fate.Waiting && only.Contains(fate.Id) && fate.Level <= world.PlayerLevel).Id;

    public static string Overview(IReadOnlyList<(string Name, uint Zone)> drops, IReadOnlyList<uint> left, uint current, string currentName)
    {
        var zones = drops.GroupBy(drop => drop.Name, drop => drop.Zone).ToList();
        string Names(Func<IEnumerable<uint>, bool> which) => string.Join(", ", zones.Where(drop => which(drop)).Select(drop => drop.Key));
        var now = left.Contains(current) ? Names(drop => drop.Contains(current)) : string.Empty;
        var later = Names(drop => !(left.Contains(current) && drop.Contains(current)) && drop.Any(left.Contains));
        var have = Names(drop => !drop.Any(left.Contains));
        string[] lines =
        [
            now.Length > 0 ? $"● {now} - {currentName}" : string.Empty,
            later.Length > 0 ? $"· {later}" : string.Empty,
            have.Length > 0 ? $"✓ {have} ({zones.Count(drop => !drop.Any(left.Contains))} / {zones.Count})" : string.Empty,
        ];
        return string.Join("\n", lines.Where(line => line.Length > 0));
    }

    public static FateInfo? Pick(IReadOnlyList<FateInfo> fates, Vector3 from, int playerLevel, IReadOnlyCollection<ushort>? only = null) =>
        fates.Where(fate => !fate.Waiting && (!fate.Avoid || only?.Contains(fate.Id) == true) && (only is null || only.Contains(fate.Id)) && fate.Level <= playerLevel && fate is { SecondsLeft: >= MinSecondsLeft, Progress: < MaxProgress })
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
            ZonesLeft = zones();
            isDone = done?.Invoke() ?? ZonesLeft.Count == 0;
        }

        if (isDone || checkOver)
        {
            if (!world.InCombat || world.Dead)
            {
                StopFight();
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
        if (ZonesLeft.Count > 0 && !ZonesLeft.Contains(CurrentZone))
        {
            if (world.Travelling)
            {
                world.StopTravel();
            }

            NextZone(now);
        }

        switch (phase)
        {
            case Phase.Zone:
                if (world.Territory == CurrentZone && !world.Travelling)
                {
                    travelStarted = false;
                    fatesInZone = 0;
                    Next(Phase.Pick, now);
                }
                else if (world is { TravelPausing: true, InCombat: true })
                {
                    world.StopTravel();
                    travelStarted = false;
                }
                else if (world.TravelStopped)
                {
                    Fail(FarmFailure.Travel, world.TravelError);
                }
                else if (now - phaseStarted > TravelTimeoutMs)
                {
                    world.StopTravel();
                    Fail(FarmFailure.Travel, null);
                }
                else if (world is { Travelling: false, InCombat: true })
                {
                    travelStarted = false;
                    FightOff(now);
                }
                else if (!world.Travelling)
                {
                    StopFight();
                    if (travelStarted)
                    {
                        Fail(FarmFailure.Travel, world.TravelError);
                        break;
                    }

                    travelStarted = true;
                    if (world.TravelToZone(CurrentZone) is { } error)
                    {
                        Fail(FarmFailure.Travel, error);
                    }
                }

                break;
            case Phase.Pick:
                if ((repairing || world.CurrentFate == 0) && world.Repairing())
                {
                    repairing = true;
                    break;
                }

                if (repairing)
                {
                    repairing = false;
                    Next(Phase.Zone, now);
                    break;
                }

                if (world.CurrentFate != 0 && !skipped.Contains(world.CurrentFate) && world.Fates.Any(active => active.Id == world.CurrentFate && Wanted(active))
                    && !(IsFiller(world.CurrentFate) && NextFate() is not null))
                {
                    target = world.CurrentFate;
                    Next(Phase.ToFate, now);
                    break;
                }

                // Fillers keep the quiet clock running, so the zone still changes on time.
                if (checkMs is null && NextFate() is null && ((WaitingFate() is { } next && IsFiller(next.Id)) || NextFiller() is not null))
                {
                    quietSince = quietSince < 0 ? now : quietSince;
                    if (ZonesLeft.Count > 1 && now - quietSince > BookQuietMs)
                    {
                        NextZone(now);
                        break;
                    }
                }

                if (NextFate() is null && WaitingFate() is { } waiting)
                {
                    quietSince = IsFiller(waiting.Id) ? quietSince : -1;
                    target = waiting.Id;
                    lastStartStep = long.MinValue;
                    world.StopTravel();
                    Next(Phase.StartFate, now);
                    break;
                }

                if ((NextFate() ?? NextFiller()) is { } fate)
                {
                    quietSince = IsFiller(fate.Id) ? quietSince : -1;
                    target = fate.Id;
                    var inside = fate.Radius / 2;
                    var again = fate.Id == middleBlocked;
                    // Without the height, a route ends at once on a ledge above the FATE, again and again.
                    if (world.TravelToFate(CurrentZone, fate.Position, again ? inside : Math.Min(Middle, inside), again) is { } error)
                    {
                        Fail(FarmFailure.Travel, error);
                        break;
                    }

                    Next(Phase.ToFate, now);
                    break;
                }

                if (LeftAlone is var (ignored, why) && ignored != leftAlone)
                {
                    leftAlone = ignored;
                    log?.Invoke($"FATE farm: leaving {world.Fates.First(active => active.Id == ignored)} alone: {why}");
                }

                quietSince = quietSince < 0 ? now : quietSince;
                if (CanLeave && now - quietSince > QuietMs)
                {
                    NextZone(now);
                }

                break;
            case Phase.StartFate:
                if (world.Fates.FirstOrDefault(active => active.Id == target) is not { Id: not 0 } started)
                {
                    Next(Phase.Pick, now);
                }
                else if (!started.Waiting)
                {
                    Next(Phase.Pick, now);
                }
                else if (world.TravelStopped)
                {
                    Fail(FarmFailure.Travel, world.TravelError);
                }
                else if (now - phaseStarted > StartTimeoutMs)
                {
                    skipped.Add(target);
                    Next(Phase.Pick, now);
                }
                else if (lastStartStep == long.MinValue || now - lastStartStep >= StartStepMs)
                {
                    lastStartStep = now;
                    if (world.StartFate(target) is not null)
                    {
                        skipped.Add(target);
                        Next(Phase.Pick, now);
                    }
                }

                break;
            case Phase.ToFate:
                // The FATE counts as joined while still flying over it, where nothing can fight.
                if (world.CurrentFate == target && !world.Mounted)
                {
                    world.StopTravel();
                    Fight(now);
                }
                else if (world.Fates.All(active => active.Id != target))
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
                else if (world.TravelStopped)
                {
                    Fail(FarmFailure.Travel, world.TravelError);
                }
                else if (!world.Travelling && now - phaseStarted > 5_000)
                {
                    if (middleBlocked == target && !world.InCombat && world.TravelError is { } unreachable)
                    {
                        if (only?.Contains(target) == true)
                        {
                            Fail(FarmFailure.Travel, unreachable);
                            break;
                        }

                        skipped.Add(target);
                    }

                    middleBlocked = target;
                    Next(Phase.Pick, now);
                }

                break;
            case Phase.Fight:
                var running = world.Fates.Any(active => active.Id == target);
                if (!running || world.CurrentFate != target)
                {
                    // Falling off a ledge leaves the FATE; going back to the same spot falls again.
                    if (running && only is null && ++exits >= MaxExits && LeaveFate(now))
                    {
                        break;
                    }

                    StopFight();
                    if ((only is not null && CanLeave && ++fatesInZone >= BookFatesPerZone) || (checkMs is not null && IsFiller(target) && NextFate() is null))
                    {
                        NextZone(now);
                        break;
                    }

                    Next(Phase.Pick, now);
                }
                else if (IsFiller(target) && NextFate() is not null)
                {
                    StopFight();
                    Next(Phase.Pick, now);
                }
                else if (!IsStuck(now) || !LeaveFate(now))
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
            if (fought != target)
            {
                (fought, foughtSince, progress, progressedAt, exits) = (target, now, -1, now, 0);
            }

            Next(Phase.Fight, now);
        }
    }

    private FateInfo? NextFate() => Pick([.. world.Fates.Where(fate => !skipped.Contains(fate.Id))], world.PlayerPosition, world.PlayerLevel, only);

    private FateInfo? NextFiller() => filler is null ? null
        : Pick([.. world.Fates.Where(fate => !skipped.Contains(fate.Id) && (only is null || !only.Contains(fate.Id)) && filler(fate))], world.PlayerPosition, world.PlayerLevel);

    private FateInfo? WaitingFate() =>
        world.Fates.Where(fate => fate.Waiting && !skipped.Contains(fate.Id) && fate.Level <= world.PlayerLevel && Wanted(fate))
            .OrderBy(fate => IsFiller(fate.Id))
            .ThenBy(fate => Vector3.Distance(world.PlayerPosition, fate.Position))
            .Cast<FateInfo?>()
            .FirstOrDefault();

    private FateSkip? WhyLeftAlone(FateInfo fate) =>
        skipped.Contains(fate.Id) ? FateSkip.GaveUp
        : fate.Avoid && only is null ? FateSkip.BossOrEscort
        : fate.Level > world.PlayerLevel ? FateSkip.TooHigh
        : fate is { Waiting: false } and ({ SecondsLeft: < MinSecondsLeft } or { Progress: >= MaxProgress }) ? FateSkip.AlmostOver
        : null;

    private bool IsFiller(ushort fate) => only is not null && !only.Contains(fate);

    private bool Wanted(FateInfo fate) =>
        only is null ? !fate.Avoid : only.Contains(fate.Id) || (!fate.Avoid && filler?.Invoke(fate) == true);

    private bool IsStuck(long now)
    {
        var current = world.Fates.First(fate => fate.Id == target).Progress;
        if (current != progress)
        {
            (progress, progressedAt) = (current, now);
        }

        return (only is null || IsFiller(target)) && (now - progressedAt > StalledMs || (now - foughtSince > LongFateMs && current < MaxProgress));
    }

    private bool LeaveFate(long now)
    {
        skipped.Add(target);
        var other = NextFate() is not null;
        if (!other && !CanLeave)
        {
            skipped.Remove(target);
            return false;
        }

        StopFight();
        if (other)
        {
            Next(Phase.Pick, now);
        }
        else
        {
            NextZone(now);
        }

        return true;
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

    private void StopFight(bool dropTarget = true)
    {
        if (fighting)
        {
            fighting = false;
            world.StopFighting();
            if (dropTarget)
            {
                world.ClearTarget();
            }
        }
    }

    private void NextZone(long now)
    {
        if (checkMs is not null)
        {
            checkOver = true;
            StopFight();
            return;
        }

        CurrentZone = order.SkipWhile(zone => zone != CurrentZone).Skip(1).Concat(order).FirstOrDefault(ZonesLeft.Contains, ZonesLeft[0]);
        quietSince = -1;
        travelStarted = false;
        Next(Phase.Zone, now);
    }

    private void Next(Phase next, long now)
    {
        if (next != phase)
        {
            log?.Invoke($"FATE farm: {phase} -> {next}, FATE {target}, zone {CurrentZone}, current {world.CurrentFate}, in combat {world.InCombat}");
        }

        phase = next;
        phaseStarted = now;
    }

    private void Stop(Phase next)
    {
        StopFight(dropTarget: false);
        if (repairing)
        {
            repairing = false;
            world.StopRepair();
        }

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
