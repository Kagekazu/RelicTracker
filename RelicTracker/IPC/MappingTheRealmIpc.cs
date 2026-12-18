using System.Numerics;
using System.Threading;
using ECommons.EzIpcManager;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

internal static class MappingTheRealmIpc
{
    private const string InternalName = "MappingTheRealm";
    private const int MinApiVersion = 8;

    [EzIPC] private static Func<int> ApiVersion { get; set; } = null!;
    [EzIPC] private static Func<bool> IsPathing { get; set; } = null!;
    [EzIPC] private static Func<uint, uint, float, MovementOptions?, Task?> PathToInteractableById { get; set; } = null!;
    [EzIPC] private static Func<uint, Vector3, float, bool, MovementOptions?, Task?> PathToArea { get; set; } = null!;
    [EzIPC] private static Func<uint, MovementOptions?, Task?> PathToTerritory { get; set; } = null!;
    [EzIPC] private static Func<uint[], MovementOptions?, Task?> PathToNearestEobj { get; set; } = null!;
    [EzIPC] private static Action Stop { get; set; } = null!;
    private const long StopWaitMs = 5_000;
    private static Task? _route;
    private static Task? _stopped;
    private static long _stoppedAt;
    private static Func<Task?>? _next;
    private static string? _nextError;

    static MappingTheRealmIpc() => EzIPC.Init(typeof(MappingTheRealmIpc), InternalName, SafeWrapper.AnyException);

    public static bool IsEnabled => IpcGate.IsLoaded(InternalName);

    public static bool IsReady => ApiVersion() >= MinApiVersion;

    // Range 0 stops at the game's interaction range.
    public static bool TryTravelTo(uint territoryId, uint dataId, out string? error) =>
        TryRoute(() => PathToInteractableById(territoryId, dataId, 0f, null), out error);

    public static bool TryTravelToArea(uint territoryId, Vector3 center, float radius, out string? error) =>
        TryRoute(() => PathToArea(territoryId, center, radius, false, null), out error);

    public static bool TryWalkTo(uint territoryId, Vector3 center, float radius, out string? error) =>
        TryRoute(() => PathToArea(territoryId, center, radius, false, new() { UseMount = false, UseFlight = false, UseAetherytes = false, UseAethernet = false, UseWarps = false, UseChocoboPorter = false }), out error);

    public static bool TryTravelToTerritory(uint territoryId, out string? error) =>
        TryRoute(() => PathToTerritory(territoryId, null), out error);

    public static bool TryTravelToNearestObject(uint[] dataIds, out string? error) =>
        TryRoute(() => PathToNearestEobj(dataIds, null), out error);

    private static bool TryRoute(Func<Task?> start, out string? error)
    {
        error = null;
        if (!IsReady)
        {
            error = ApiVersion() > 0 ? IntegrationsStrings.MappingTheRealmIsTooOld : IntegrationsStrings.MappingTheRealmIsntLoaded;
            return false;
        }

        // MappingTheRealm refuses a route while another is running or still stopping, so a new one replaces ours and waits for it.
        if (IsTravelling())
        {
            StopOurs();
        }

        _nextError = null;
        if (Stopping)
        {
            _next = start;
            return true;
        }

        return Begin(start, out error);
    }

    private static bool Stopping => _stopped is { IsCompleted: false } && Environment.TickCount64 - _stoppedAt < StopWaitMs;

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

    // A route's task can finish when movement is handed over, so a finished task still waits for IsPathing.
    public static bool IsTravelling()
    {
        if (_next is { } next)
        {
            if (Stopping)
            {
                return true;
            }

            _next = null;
            Begin(next, out _nextError);
        }

        return _route is { IsCompletedSuccessfully: true } ? IsPathing() : _route is { IsCompleted: false };
    }

    public static string? RouteError() => _nextError ?? _route switch
    {
        { IsFaulted: true } route => route.Exception?.GetBaseException().Message,
        { IsCanceled: true } => IntegrationsStrings.MappingTheRealmRouteStopped,
        _ => null,
    };

    public static void StopOurs()
    {
        _next = null;
        if (_route != null)
        {
            (_stopped, _stoppedAt) = (_route, Environment.TickCount64);
            _route = null;
            Stop();
        }
    }

    // From MappingTheRealm's docs/MovementOptions.cs (via Questionable); null leaves its own settings.
    internal sealed record MovementOptions
    {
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
