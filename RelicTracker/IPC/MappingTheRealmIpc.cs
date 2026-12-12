using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.Ipc;
using ECommons.Reflection;

namespace RelicTracker.IPC;

internal static class MappingTheRealmIpc
{
    private const string InternalName = "MappingTheRealm";
    private const int MinApiVersion = 8;
    private const long BindRetryMs = 5_000;

    private static ICallGateSubscriber<int>? _apiVersion;
    private static ICallGateSubscriber<bool>? _isPathing;
    private static ICallGateSubscriber<uint, uint, float, MovementOptions?, Task>? _pathToInteractableById;
    private static ICallGateSubscriber<uint, System.Numerics.Vector3, float, bool, MovementOptions?, Task>? _pathToArea;
    private static ICallGateSubscriber<uint, MovementOptions?, Task>? _pathToTerritory;
    private static ICallGateSubscriber<uint[], MovementOptions?, Task>? _pathToNearestEobj;
    private static ICallGateSubscriber<object>? _stop;
    private static long _lastBindAttemptTick;
    private static Task? _route;

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    public static bool IsReady
    {
        get
        {
            EnsureBound();
            try
            {
                return _apiVersion?.InvokeFunc() >= MinApiVersion;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public static void Dispose()
    {
        StopOurs();
        _apiVersion = null;
        _isPathing = null;
        _pathToInteractableById = null;
        _pathToArea = null;
        _pathToTerritory = null;
        _pathToNearestEobj = null;
        _stop = null;
        _lastBindAttemptTick = 0;
    }

    // Range 0 stops at the game's interaction range.
    public static bool TryTravelTo(uint territoryId, uint dataId, out string? error) =>
        TryRoute(() => _pathToInteractableById!.InvokeFunc(territoryId, dataId, 0f, null), _pathToInteractableById, out error);

    public static bool TryTravelToArea(uint territoryId, System.Numerics.Vector3 center, float radius, out string? error) =>
        TryRoute(() => _pathToArea!.InvokeFunc(territoryId, center, radius, false, null), _pathToArea, out error);

    public static bool TryTravelToTerritory(uint territoryId, out string? error) =>
        TryRoute(() => _pathToTerritory!.InvokeFunc(territoryId, null), _pathToTerritory, out error);

    public static bool TryTravelToNearestObject(uint[] dataIds, out string? error) =>
        TryRoute(() => _pathToNearestEobj!.InvokeFunc(dataIds, null), _pathToNearestEobj, out error);

    private static bool TryRoute(Func<Task> start, object? gate, out string? error)
    {
        error = null;
        if (!IsReady || gate == null)
        {
            error = IsEnabled && _apiVersion != null
                ? Resources.Integrations.IntegrationsStrings.MappingTheRealmIsTooOld
                : Resources.Integrations.IntegrationsStrings.MappingTheRealmIsntLoaded;
            return false;
        }

        try
        {
            var route = start();
            route.ContinueWith(static task => _ = task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            _route = route;
            return true;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] MappingTheRealm route failed to start.");
            error = Resources.Integrations.IntegrationsStrings.MappingTheRealmDidntStartTheRoute;
            return false;
        }
    }

    // A route's task can finish when movement is handed over, so a finished task still waits for IsPathing.
    public static bool IsTravelling()
    {
        if (_route is not { IsCompletedSuccessfully: true })
        {
            return _route is { IsCompleted: false };
        }

        try
        {
            return _isPathing?.InvokeFunc() == true;
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] MappingTheRealm.IsPathing failed.");
            return false;
        }
    }

    public static string? RouteError() => _route switch
    {
        { IsFaulted: true } route => route.Exception?.GetBaseException().Message,
        { IsCanceled: true } => Resources.Integrations.IntegrationsStrings.MappingTheRealmRouteStopped,
        _ => null,
    };

    public static void StopOurs()
    {
        if (_route == null)
        {
            return;
        }

        _route = null;
        try
        {
            _stop?.InvokeAction();
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] MappingTheRealm.Stop failed.");
        }
    }

    private static void EnsureBound()
    {
        if (_apiVersion != null)
        {
            return;
        }

        long now = Environment.TickCount64;
        if (_lastBindAttemptTick != 0 && now - _lastBindAttemptTick < BindRetryMs)
        {
            return;
        }

        _lastBindAttemptTick = now;
        if (!IsEnabled)
        {
            return;
        }

        try
        {
            _isPathing = Svc.PluginInterface.GetIpcSubscriber<bool>("MappingTheRealm.IsPathing");
            _pathToInteractableById = Svc.PluginInterface.GetIpcSubscriber<uint, uint, float, MovementOptions?, Task>("MappingTheRealm.PathToInteractableById");
            _pathToArea = Svc.PluginInterface.GetIpcSubscriber<uint, System.Numerics.Vector3, float, bool, MovementOptions?, Task>("MappingTheRealm.PathToArea");
            _pathToTerritory = Svc.PluginInterface.GetIpcSubscriber<uint, MovementOptions?, Task>("MappingTheRealm.PathToTerritory");
            _pathToNearestEobj = Svc.PluginInterface.GetIpcSubscriber<uint[], MovementOptions?, Task>("MappingTheRealm.PathToNearestEobj");
            _stop = Svc.PluginInterface.GetIpcSubscriber<object>("MappingTheRealm.Stop");
            _apiVersion = Svc.PluginInterface.GetIpcSubscriber<int>("MappingTheRealm.ApiVersion");
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] MappingTheRealm IPC not available yet.");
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
