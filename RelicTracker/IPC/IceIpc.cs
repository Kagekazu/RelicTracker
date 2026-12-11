using Dalamud.Plugin.Ipc;
using ECommons.Reflection;
using RelicTracker.Resources;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

// Ice's Cosmic Exploration: a relic run takes one class to one tool stage, Researchingway turn-in included.
internal static class IceIpc
{
    private const string InternalName = "ICE";
    public const int ApiVersion = 1;

    private static ICallGateSubscriber<int>? _apiVersion;
    private static ICallGateSubscriber<uint, int, uint, bool>? _start;
    private static ICallGateSubscriber<string>? _status;
    private static ICallGateSubscriber<object>? _stop;
    private static bool _ours;

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    // An ICE without the relic-run calls (older, or a newer breaking one) counts as missing.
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
                Svc.Log.Debug(ex, "[Reliquary] ICE.ApiVersion failed.");
                return false;
            }
        }
    }

    public static bool TryStartRelicRun(uint job, int targetStage, uint battleJob, out string? error)
    {
        error = null;
        if (!IsReady)
        {
            error = IntegrationsStrings.IceIsntLoaded;
            return false;
        }

        try
        {
            _ours = _start!.InvokeFunc(job, targetStage, battleJob);
            if (!_ours)
            {
                error = Loc.Format(IntegrationsStrings.IceRefusedTheRun, Status() ?? string.Empty);
            }

            return _ours;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] ICE.StartRelicRun failed.");
            error = Loc.Format(IntegrationsStrings.IceRefusedTheRun, string.Empty);
            return false;
        }
    }

    // "Idle", "Running", "Done" or "Stopped: reason".
    public static string? Status()
    {
        try
        {
            return IsReady ? _status!.InvokeFunc() : null;
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] ICE.RelicRunStatus failed.");
            return null;
        }
    }

    public static bool IsRunningOurs()
    {
        if (_ours && Status() != "Running")
        {
            _ours = false;
        }

        return _ours;
    }

    // ICE's StopRelicRun only ends a relic run, never the player's own ICE run.
    public static void StopOurs()
    {
        if (!_ours)
        {
            return;
        }

        _ours = false;
        try
        {
            _stop?.InvokeAction();
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] ICE.StopRelicRun failed.");
        }
    }

    public static void Dispose()
    {
        StopOurs();
        _apiVersion = null;
        _start = null;
        _status = null;
        _stop = null;
    }

    private static void Bind()
    {
        if (_apiVersion != null || !IsEnabled)
        {
            return;
        }

        try
        {
            _start = Svc.PluginInterface.GetIpcSubscriber<uint, int, uint, bool>("ICE.StartRelicRun");
            _status = Svc.PluginInterface.GetIpcSubscriber<string>("ICE.RelicRunStatus");
            _stop = Svc.PluginInterface.GetIpcSubscriber<object>("ICE.StopRelicRun");
            _apiVersion = Svc.PluginInterface.GetIpcSubscriber<int>("ICE.ApiVersion");
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] ICE IPC not available yet.");
        }
    }
}
