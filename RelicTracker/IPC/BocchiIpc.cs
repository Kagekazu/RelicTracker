using Dalamud.Plugin.Ipc;
using ECommons.Reflection;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

// Stop only ends a farm Reliquary started; BOCCHI also ignores it for the player's own runs.
internal static class BocchiIpc
{
    private const string InternalName = "BOCCHI";
    public const int ApiVersion = 1;

    private static ICallGateSubscriber<int>? _apiVersion;
    private static ICallGateSubscriber<bool>? _isReady;
    private static ICallGateSubscriber<uint[], uint[], bool>? _start;
    private static ICallGateSubscriber<object>? _stop;
    private static ICallGateSubscriber<bool>? _isRunning;
    private static bool _farming;

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    // A BOCCHI without this API (older, or a newer breaking one) counts as missing.
    public static bool IsReady
    {
        get
        {
            Bind();
            try
            {
                return _apiVersion?.HasFunction == true && _apiVersion.InvokeFunc() == ApiVersion;
            }
            catch (Exception ex)
            {
                Svc.Log.Debug(ex, "[Reliquary] BOCCHI ApiVersion failed.");
                return false;
            }
        }
    }

    public static bool CanFarmHere()
    {
        try
        {
            return IsReady && _isReady!.InvokeFunc();
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] BOCCHI RelicFarm.IsReady failed.");
            return false;
        }
    }

    public static bool TryStartFarm(uint[] fates, uint[] criticalEncounters, out string? error)
    {
        error = null;
        if (!IsReady)
        {
            error = IntegrationsStrings.BocchiIsntLoaded;
            return false;
        }

        try
        {
            _farming = _start!.InvokeFunc(fates, criticalEncounters);
            if (!_farming)
            {
                error = IntegrationsStrings.BocchiDidntStartTheFarm;
            }

            return _farming;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] BOCCHI RelicFarm.Start failed.");
            error = IntegrationsStrings.BocchiDidntStartTheFarm;
            return false;
        }
    }

    public static bool IsFarming()
    {
        try
        {
            return IsReady && _isRunning!.InvokeFunc();
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] BOCCHI RelicFarm.IsRunning failed.");
            return false;
        }
    }

    public static void StopOurs()
    {
        if (!_farming)
        {
            return;
        }

        _farming = false;
        try
        {
            if (IsReady)
            {
                _stop!.InvokeAction();
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] BOCCHI RelicFarm.Stop failed.");
        }
    }

    public static void Dispose()
    {
        StopOurs();
        _apiVersion = null;
        _isReady = null;
        _start = null;
        _stop = null;
        _isRunning = null;
    }

    private static void Bind()
    {
        if (_apiVersion != null || !IsEnabled)
        {
            return;
        }

        try
        {
            _isReady = Svc.PluginInterface.GetIpcSubscriber<bool>("BOCCHI.RelicFarm.IsReady");
            _start = Svc.PluginInterface.GetIpcSubscriber<uint[], uint[], bool>("BOCCHI.RelicFarm.Start");
            _stop = Svc.PluginInterface.GetIpcSubscriber<object>("BOCCHI.RelicFarm.Stop");
            _isRunning = Svc.PluginInterface.GetIpcSubscriber<bool>("BOCCHI.RelicFarm.IsRunning");
            _apiVersion = Svc.PluginInterface.GetIpcSubscriber<int>("BOCCHI.ApiVersion");
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] BOCCHI IPC not available yet.");
        }
    }
}
