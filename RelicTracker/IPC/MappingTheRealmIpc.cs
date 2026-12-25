using System.Numerics;
using System.Threading;
using ECommons.EzIpcManager;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

internal static class MappingTheRealmIpc
{
    private const string InternalName = "MappingTheRealm";

    [EzIPC] private static Func<int> ApiVersion { get; set; } = null!;
    [EzIPC] private static Func<uint, uint, float, MovementOptions?, Task?> PathToInteractableById { get; set; } = null!;
    [EzIPC] private static Func<uint, Vector3, uint, float, MovementOptions?, Task?> PathToInteractable { get; set; } = null!;
    [EzIPC] private static Func<uint, Vector3, float, bool, MovementOptions?, Task?> PathToArea { get; set; } = null!;
    [EzIPC] private static Func<uint, MovementOptions?, Task?> PathToTerritory { get; set; } = null!;
    [EzIPC] private static Func<uint[], MovementOptions?, Task?> PathToNearestEobj { get; set; } = null!;
    [EzIPC] private static Func<uint[], MovementOptions?, Task?> PathToNearestEnpc { get; set; } = null!;
    [EzIPC] private static Func<ulong, float, float, bool, MovementOptions?, Task?> FollowObject { get; set; } = null!;
    [EzIPC] private static Func<uint, Task?> VisitWorld { get; set; } = null!;
    [EzIPC] private static Func<bool> IsMoving { get; set; } = null!;
    [EzIPC] private static Func<bool> IsPathfinding { get; set; } = null!;
    [EzIPC] private static Func<(uint TerritoryId, bool GroundReady, bool FlightReady, bool JumpsReady, bool IsBuilding, float Progress)> GetMeshStatus { get; set; } = null!;
    [EzIPC] private static Action Stop { get; set; } = null!;
    private const long StopWaitMs = 5_000;
    private const long WalkWaitMs = 5_000;
    private static Task? _route;
    private static Task? _stopped;
    private static long _stoppedAt;
    private static Func<Task?>? _next;
    private static string? _nextError;
    private static long _pausedUntil;
    private static long? _walkWaitUntil;
    private static long _mapBuildMs;
    private static long? _mapBuildSeen;
    private const int MaxCombatRetries = 3;
    private const long CombatRetryMs = 1_000;
    private static Func<Task?>? _teleport;
    private static bool _attacked;
    private static int _retries;

    static MappingTheRealmIpc() => EzIPC.Init(typeof(MappingTheRealmIpc), InternalName, SafeWrapper.AnyException);

    public static bool IsEnabled => IpcGate.IsLoaded(InternalName);

    public static bool IsReady => ApiVersion() > 0 && IpcGate.HasFunction("MappingTheRealm.StopAsync");

    public static bool CanVisitWorlds => IsReady && IpcGate.HasFunction("MappingTheRealm.VisitWorld");

    public static bool VisitingWorld { get => field && IsTravelling(); private set; }

    public static Func<long>? TeleportPause { get; set; }

    public static Func<bool> InCombat { get; set; } = () => Svc.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat];

    public static bool Pausing => _next is not null && _pausedUntil != 0;

    public static long PauseLeftMs => Pausing ? Math.Max(0, _pausedUntil - Environment.TickCount64) : 0;

    public static bool StandingStill => _route is { IsCompleted: false } && !SomeoneWalks;

    public static int? MapProgress => _route is { IsCompleted: false } && GetMeshStatus() is { IsBuilding: true, GroundReady: false } map
        ? (int)(Math.Clamp(map.Progress, 0f, 1f) * 100) : null;

    public static long TripClock()
    {
        var now = Environment.TickCount64;
        long? building = MapProgress is null ? null : now;
        _mapBuildMs += building - _mapBuildSeen ?? 0;
        _mapBuildSeen = building;
        return now - _mapBuildMs;
    }

    public static bool TryVisitWorld(uint worldId, out string? error) =>
        VisitingWorld = TryRoute(() => VisitWorld(worldId), out error, LeavesZone);

    public static bool TryTravelTo(uint territoryId, uint dataId, out string? error) =>
        TryRoute(() => PathToInteractableById(territoryId, dataId, 0f, null), out error, () => LeavesFor(territoryId));

    public static bool TryTravelToObject(uint territoryId, Vector3 position, uint dataId, float range, out string? error) =>
        TryRoute(() => PathToInteractable(territoryId, position, dataId, range, null), out error, () => LeavesFor(territoryId));

    public static bool TryTravelToArea(uint territoryId, Vector3 center, float radius, out string? error, bool includeHeight = false, bool land = false) =>
        TryRoute(() => PathToArea(territoryId, center, radius, includeHeight, land ? new() { LandAndDismount = true } : null), out error, () => LeavesFor(territoryId));

    public static bool TryWalkTo(uint territoryId, Vector3 center, float radius, out string? error, bool includeHeight = false) =>
        TryRoute(() => PathToArea(territoryId, center, radius, includeHeight, new() { StayInZone = true, UseMount = false, UseFlight = false, UseAetherytes = false, UseAethernet = false, UseWarps = false, UseChocoboPorter = false }), out error);

    public static bool TryApproach(ulong objectId, float reach, float gap, out string? error) =>
        TryRoute(() => FollowObject(objectId, reach, gap, true, null), out error);

    public static bool TryTravelToTerritory(uint territoryId, out string? error) =>
        TryRoute(() => PathToTerritory(territoryId, null), out error, () => LeavesFor(territoryId));

    public static bool TryTravelToNearestObject(uint[] dataIds, out string? error) =>
        TryRoute(() => PathToNearestEobj(dataIds, null), out error, LeavesZone);

    public static bool TryTravelToNearestNpc(uint[] dataIds, out string? error) =>
        TryRoute(() => PathToNearestEnpc(dataIds, null), out error, LeavesZone);

    private static bool LeavesZone() => true;

    private static bool LeavesFor(uint territory) => territory != Svc.ClientState.TerritoryType;

    private static bool TryRoute(Func<Task?> start, out string? error, Func<bool>? teleports = null)
    {
        error = null;
        VisitingWorld = false;
        if (!IsReady)
        {
            error = ApiVersion() > 0 ? IntegrationsStrings.MappingTheRealmIsTooOld : IntegrationsStrings.MappingTheRealmIsntLoaded;
            return false;
        }

        // MappingTheRealm refuses a route while another one is running or still stopping.
        if (IsTravelling())
        {
            StopOurs();
        }

        (_nextError, _walkWaitUntil) = (null, null);
        var leaves = TeleportPause is not null && teleports?.Invoke() == true;
        var pause = leaves ? TeleportPause!() : 0;
        (_teleport, _attacked, _retries) = (leaves ? start : null, false, 0);
        _pausedUntil = pause > 0 || (leaves && InCombat()) ? Environment.TickCount64 + pause : 0;
        if (_pausedUntil != 0 || Stopping || SomeoneWalks)
        {
            (_route, _next) = (null, start);
            return true;
        }

        return Begin(start, out error);
    }

    private static bool Stopping => _stopped is { IsCompleted: false } && Environment.TickCount64 - _stoppedAt < StopWaitMs;

    private static bool SomeoneWalks => IsMoving() || IsPathfinding();

    private static bool Begin(Func<Task?> start, out string? error)
    {
        error = null;
        if (start() is not { } route)
        {
            error = IntegrationsStrings.MappingTheRealmDidntStartTheRoute;
            return false;
        }

        route.ContinueWith(static task => _ = task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        _route = route;
        return true;
    }

    public static bool IsTravelling()
    {
        if (_next is { } next)
        {
            // The game refuses a teleport in combat, and that would end the step.
            if (Stopping || (_pausedUntil != 0 && (Environment.TickCount64 < _pausedUntil || InCombat())))
            {
                return true;
            }

            // MappingTheRealm refuses a route while it walks for another plugin.
            if (SomeoneWalks && Environment.TickCount64 < (_walkWaitUntil ??= Environment.TickCount64 + WalkWaitMs))
            {
                return true;
            }

            _next = null;
            Begin(next, out _nextError);
        }

        if (_teleport is { } again && _route is { } route)
        {
            _attacked |= !route.IsCompletedSuccessfully && InCombat();
            if (route.IsFaulted && _attacked && _retries < MaxCombatRetries)
            {
                _retries++;
                (_route, _next, _attacked, _pausedUntil) = (null, again, false, Environment.TickCount64 + CombatRetryMs);
                return true;
            }
        }

        return _route is { IsCompleted: false };
    }

    public static string? RouteError() => _nextError ?? _route switch
    {
        { IsFaulted: true } route => route.Exception?.GetBaseException().Message,
        { IsCanceled: true } => IntegrationsStrings.MappingTheRealmRouteStopped,
        _ => null,
    };

    public static bool RouteStopped => _route is { IsCanceled: true };

    public static void StopOurs()
    {
        var route = _route;
        (_next, _nextError, _route, _teleport) = (null, null, null, null);
        if (route is { IsCompleted: false })
        {
            (_stopped, _stoppedAt) = (route, Environment.TickCount64);
            Stop();
        }
    }

    // From MappingTheRealm's docs/MovementOptions.cs (via Questionable); null leaves its own settings.
    internal sealed record MovementOptions
    {
        public bool? StayInZone { get; init; }
        public bool? LandAndDismount { get; init; }
        public string? Profile { get; init; }
        public bool? PreferCheapest { get; init; }
        public bool? PreferFastest { get; init; }
        public int? MinimumPaidTravelSavingsSeconds { get; init; }
        public bool? UseMount { get; init; }
        public bool? UseMountRoulette { get; init; }
        public uint? MountId { get; init; }
        public bool? UseFlight { get; init; }
        public bool? UseSprint { get; init; }
        public uint? MinMountDistance { get; init; }
        public uint? MinRunDistance { get; init; }
        public bool? UseAetherytes { get; init; }
        public bool? UseAethernet { get; init; }
        public bool? UseWarps { get; init; }
        public bool? UseChocoboPorter { get; init; }
        public bool? UseConnectionCheck { get; init; }
        public int? MinimumGilReserve { get; init; }
        public uint[]? ExcludedAetheryteIds { get; init; }
    }
}
