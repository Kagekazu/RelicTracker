using System.Numerics;

namespace RelicTracker.Runner.Fates;

public readonly record struct FateInfo(ushort Id, Vector3 Position, float Radius, int Level, long SecondsLeft, int Progress, bool Escort, bool Waiting = false, bool Boss = false, bool QuestOnly = false)
{
    public bool Avoid => Escort || Boss || QuestOnly;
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
    void FollowEscort(ushort fate, Vector3 spot, float reach, float gap);
    Vector3? EscortNpc(ushort fate);
    bool MobsNear(ushort fate, Vector3 spot, float range);
    bool Travelling { get; }
    bool TravelPausing { get; }
    bool TravelIdle { get; }
    string? TravelError { get; }
    bool TravelStopped { get; }
    void StopTravel();
    bool Mounted { get; }
    void Dismount();
    string? StartFighting();
    string? StartFate(ushort fate);
    void AnswerFateNpc();
    void KeepFighting();
    void PauseFighting(bool pause);
    void StopFighting();
    void ClearTarget();
    bool Repairing();
    void StopRepair();
}

public enum FarmActivity { ToZone, FightingOff, Repairing, Waiting, Starting, ToFate, Fighting }

public enum FateSkip { QuestOnly, BossOrEscort, TooHigh, AlmostOver, GaveUp }

public enum FarmFailure { None, Died, Duty, Travel, Fighting }

public sealed class FateFarm(IFateWorld world, Func<long> clockMs, Func<IReadOnlyList<uint>> zones, Func<bool>? done = null, IReadOnlyCollection<ushort>? only = null,
    Action<string>? log = null, long? checkMs = null, IReadOnlyCollection<ushort>? leadIns = null) : IRun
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
    private const long LeftFateMs = 3_000;
    private const long SkipMs = 15 * 60_000;
    private const long DismountMs = 1_000;
    public const int BookFatesPerZone = 4;
    public const long LeadInWaitMs = 5 * 60_000;
    private const float Middle = 5f;
    private const long StartTimeoutMs = 2 * 60_000;
    private const long StartStepMs = 1_000;
    private const long SkipTalkMs = 500;
    private const float EscortGap = 12f;
    private const float EscortFightGap = 20f;
    private const float EscortReach = 3f;
    private const long EscortWalkMs = 1_000;
    private const long EscortRetryMs = 5_000;
    private const long HeldMs = 3_000;

    private enum Phase { Zone, Pick, StartFate, ToFate, Fight, Done }

    private Phase phase = Phase.Zone;
    private IReadOnlyList<uint> order = [];
    private long phaseStarted;
    private long quietSince = -1;
    private ushort target;
    private ushort middleBlocked;
    private readonly Dictionary<ushort, long> skippedUntil = [];
    private ushort fought;
    private long foughtSince;
    private int progress;
    private long progressedAt;
    private int exits;
    private long leftAt = -1;
    private bool fighting;
    private bool following;
    private long lastFollow = long.MinValue;
    private bool repairing;
    private int fatesInZone;
    private bool travelStarted;
    private long idleSince = -1;
    private long lastDoneCheck = long.MinValue;
    private bool isDone;
    private bool checkOver;
    private long lastFightCheck;
    private long lastDismount;
    private long lastStartStep;
    private long lastTalkSkip = long.MinValue;
    private ushort leftAlone;
    private long stayUntil = long.MinValue;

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
        : Math.Max(0, Math.Max(QuietMs - (clockMs() - quietSince), stayUntil == long.MinValue ? 0 : stayUntil - clockMs()));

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
        // The start NPC talks on after the FATE has begun and Boss Mod only opens the hand-in; an open window blocks every action.
        if (phase != Phase.StartFate && (lastTalkSkip == long.MinValue || clock - lastTalkSkip >= SkipTalkMs))
        {
            lastTalkSkip = clock;
            world.AnswerFateNpc();
        }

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

        // MappingTheRealm waits for combat to end before a teleport, without a limit.
        idleSince = world is { InCombat: true, Travelling: true, TravelIdle: true } ? idleSince < 0 ? now : idleSince : -1;
        var held = world.InCombat && (world.TravelPausing || (idleSince >= 0 && now - idleSince >= HeldMs));

        switch (phase)
        {
            case Phase.Zone:
                if (world.Territory == CurrentZone && !world.Travelling)
                {
                    travelStarted = false;
                    fatesInZone = 0;
                    Next(Phase.Pick, now);
                }
                else if (held)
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

                if (world.CurrentFate != 0 && !Skipped(world.CurrentFate) && world.Fates.Any(active => active.Id == world.CurrentFate && Wanted(active)))
                {
                    target = world.CurrentFate;
                    Next(Phase.ToFate, now);
                    break;
                }

                if (NextFate() is null && WaitingFate() is { } waiting)
                {
                    quietSince = -1;
                    target = waiting.Id;
                    lastStartStep = long.MinValue;
                    world.StopTravel();
                    Next(Phase.StartFate, now);
                    break;
                }

                if (NextFate() is { } fate)
                {
                    quietSince = -1;
                    target = fate.Id;
                    var inside = fate.Radius / 2;
                    var again = fate.Id == middleBlocked;
                    var away = Vector3.Distance(world.PlayerPosition, fate.Position);
                    // A radius that already covers the player ends the route at once, hanging in the air above the FATE.
                    var retry = away < inside ? away / 2 : inside;
                    // Without the height, a route ends at once on a ledge above the FATE, again and again.
                    if (world.TravelToFate(CurrentZone, fate.Position, again ? retry : Math.Min(Middle, inside), again) is { } error)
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
                // The second FATE of a chain comes up here soon after the first, and leaving would miss it.
                if (now >= stayUntil && CanLeave && now - quietSince > QuietMs)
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
                    Skip(target, now);
                    Next(Phase.Pick, now);
                }
                else if (lastStartStep == long.MinValue || now - lastStartStep >= StartStepMs)
                {
                    lastStartStep = now;
                    if (world.StartFate(target) is not null)
                    {
                        Skip(target, now);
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
                    StopFight();
                    world.StopTravel();
                    Next(Phase.Pick, now);
                }
                else if (held)
                {
                    world.StopTravel();
                    Engage();
                }
                else if (fighting && world.InCombat)
                {
                    FightOff(now);
                }
                else if (fighting)
                {
                    StopFight();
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

                        Skip(target, now);
                    }

                    middleBlocked = target;
                    Next(Phase.Pick, now);
                }

                break;
            case Phase.Fight:
                var running = world.Fates.Any(active => active.Id == target);
                leftAt = running && world.CurrentFate == 0 ? leftAt < 0 ? now : leftAt : -1;
                // The game can report no FATE for a moment, many times in a row, while standing well inside one.
                if (leftAt >= 0 && now - leftAt < LeftFateMs)
                {
                    FightOrFollow(now);
                }
                else if (!running || world.CurrentFate != target)
                {
                    // Falling off a ledge leaves the FATE; going back to the same spot falls again.
                    if (running && only is null && ++exits >= MaxExits && LeaveFate(now))
                    {
                        break;
                    }

                    StopFight();
                    var leadIn = !running && leadIns?.Contains(target) == true;
                    stayUntil = leadIn ? now + LeadInWaitMs : long.MinValue;
                    if (leadIn)
                    {
                        Next(Phase.Pick, now);
                        break;
                    }

                    if (only is not null && CanLeave && ++fatesInZone >= BookFatesPerZone)
                    {
                        NextZone(now);
                        break;
                    }

                    Next(Phase.Pick, now);
                }
                else if (!IsStuck(now) || !LeaveFate(now))
                {
                    FightOrFollow(now);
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

    private FateInfo? NextFate()
    {
        FateInfo[] open = [.. world.Fates.Where(fate => !Skipped(fate.Id))];
        return only is null || leadIns is null ? Pick(open, world.PlayerPosition, world.PlayerLevel, only)
            : Pick(open, world.PlayerPosition, world.PlayerLevel, [.. only.Except(leadIns)]) ?? Pick(open, world.PlayerPosition, world.PlayerLevel, leadIns);
    }

    private FateInfo? WaitingFate() =>
        world.Fates.Where(fate => fate.Waiting && !Skipped(fate.Id) && fate.Level <= world.PlayerLevel && Wanted(fate))
            .OrderBy(fate => leadIns?.Contains(fate.Id) == true)
            .ThenBy(fate => Vector3.Distance(world.PlayerPosition, fate.Position))
            .Cast<FateInfo?>()
            .FirstOrDefault();

    private FateSkip? WhyLeftAlone(FateInfo fate) =>
        Skipped(fate.Id) ? FateSkip.GaveUp
        : fate.QuestOnly && only is null ? FateSkip.QuestOnly
        : fate.Avoid && only is null ? FateSkip.BossOrEscort
        : fate.Level > world.PlayerLevel ? FateSkip.TooHigh
        : fate is { Waiting: false } and ({ SecondsLeft: < MinSecondsLeft } or { Progress: >= MaxProgress }) ? FateSkip.AlmostOver
        : null;

    private bool Skipped(ushort fate) => skippedUntil.TryGetValue(fate, out var until) && clockMs() < until;

    // Only for this spawn: the same FATE comes back under the same ID.
    private void Skip(ushort fate, long now) =>
        skippedUntil[fate] = now + (world.Fates.FirstOrDefault(active => active.Id == fate) is { SecondsLeft: > 0 } left ? left.SecondsLeft * 1_000 : SkipMs);

    private bool Wanted(FateInfo fate) =>
        only is null ? !fate.Avoid : only.Contains(fate.Id);

    private bool IsStuck(long now)
    {
        var current = world.Fates.First(fate => fate.Id == target).Progress;
        if (current != progress)
        {
            (progress, progressedAt) = (current, now);
        }

        return only is null && (now - progressedAt > StalledMs || (now - foughtSince > LongFateMs && current < MaxProgress));
    }

    private bool LeaveFate(long now)
    {
        Skip(target, now);
        var other = NextFate() is not null;
        if (!other && !CanLeave)
        {
            skippedUntil.Remove(target);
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
        if (following)
        {
            following = false;
            world.PauseFighting(false);
        }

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

    private void FightOrFollow(long now)
    {
        if (world.Fates.FirstOrDefault(active => active.Id == target) is { Escort: true } escort)
        {
            Follow(escort, now);
        }

        if (phase == Phase.Fight && !following)
        {
            KeepFighting(now);
        }
    }

    private void Follow(FateInfo escort, long now)
    {
        if (following && world.TravelStopped)
        {
            Fail(FarmFailure.Travel, world.TravelError);
            return;
        }

        var spot = world.EscortNpc(target) ?? escort.Position;
        var gap = Vector3.Distance(world.PlayerPosition, spot);
        var attacked = world.InCombat || world.MobsNear(target, spot, EscortFightGap);
        if (world.Travelling)
        {
            if (attacked && gap <= EscortGap)
            {
                world.StopTravel();
            }
        }
        else if (gap > (attacked ? EscortFightGap : EscortGap)
            && (lastFollow == long.MinValue || now - lastFollow >= (world.TravelError is null ? EscortWalkMs : EscortRetryMs)))
        {
            lastFollow = now;
            world.FollowEscort(target, spot, EscortReach, EscortGap);
        }

        if (following != world.Travelling)
        {
            following = !following;
            world.PauseFighting(following);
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
            if (following)
            {
                following = false;
                world.StopTravel();
            }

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
        leftAt = -1;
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
