using Dalamud.Plugin.Ipc;
using ECommons.Reflection;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

// One run of one dungeon through temporary overrides, so the player's AutoDuty settings stay as they were.
internal static class AutoDutyIpc
{
    private const string InternalName = "AutoDuty";

    private static ICallGateSubscriber<uint, int, bool, object>? _run;
    private static ICallGateSubscriber<object>? _stop;
    private static ICallGateSubscriber<bool>? _isStopped;
    private static ICallGateSubscriber<uint, bool>? _hasPath;
    private static ICallGateSubscriber<object, bool>? _pushOverrides;
    private static ICallGateSubscriber<bool>? _popOverrides;
    private static bool _ours;

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    public static bool IsReady
    {
        get
        {
            Bind();
            return _run?.HasAction == true && _isStopped?.HasFunction == true
                && _pushOverrides?.HasFunction == true && _popOverrides?.HasFunction == true;
        }
    }

    public static bool HasPath(uint territory)
    {
        try
        {
            return IsReady && _hasPath!.InvokeFunc(territory);
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] AutoDuty.ContentHasPath failed.");
            return false;
        }
    }

    // Modes are AutoDuty's DutyMode names (Support, Regular, Trial, Raid); unsynced turns on an unrestricted party (no strangers).
    public static bool TryRun(uint territory, string mode, bool unsynced, out string? error)
    {
        error = null;
        if (!IsReady)
        {
            error = IntegrationsStrings.AutoDutyIsntLoaded;
            return false;
        }

        try
        {
            Dictionary<string, string> overrides = new()
            {
                ["Meta.DutyModeEnum"] = mode,
                ["Meta.Unsynced"] = unsynced ? "true" : "false",
                ["Meta.LoopTimes"] = "1",
                ["DutyConfig.AutoExitDuty"] = "true",
            };
            if (_pushOverrides?.InvokeFunc(overrides) != true)
            {
                error = IntegrationsStrings.AutoDutyDidntStart;
                return false;
            }

            // loops 0 keeps the player's loop count; bareMode skips their end-of-run actions (logout and the like).
            _run!.InvokeAction(territory, 0, true);
            _ours = !_isStopped!.InvokeFunc();
            if (!_ours)
            {
                _popOverrides?.InvokeFunc();
                error = IntegrationsStrings.AutoDutyDidntStart;
            }

            return _ours;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] AutoDuty.Run failed for {Territory}.", territory);
            try
            {
                _popOverrides?.InvokeFunc();
            }
            catch (Exception popEx)
            {
                Svc.Log.Debug(popEx, "[Reliquary] AutoDuty.PopConfigOverrides failed.");
            }

            error = IntegrationsStrings.AutoDutyDidntStart;
            return false;
        }
    }

    public static bool IsRunningOurs()
    {
        try
        {
            if (_ours && _isStopped?.InvokeFunc() == true)
            {
                _ours = false;
            }

            return _ours;
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] AutoDuty.IsStopped failed.");
            return false;
        }
    }

    // Stop isn't owner-scoped, so only for our run; stopping also pops the overrides.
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
            Svc.Log.Debug(ex, "[Reliquary] AutoDuty.Stop failed.");
        }
    }

    public static void Dispose()
    {
        StopOurs();
        _run = null;
        _stop = null;
        _isStopped = null;
        _hasPath = null;
        _pushOverrides = null;
        _popOverrides = null;
    }

    private static void Bind()
    {
        if (_run != null || !IsEnabled)
        {
            return;
        }

        try
        {
            _stop = Svc.PluginInterface.GetIpcSubscriber<object>("AutoDuty.Stop");
            _isStopped = Svc.PluginInterface.GetIpcSubscriber<bool>("AutoDuty.IsStopped");
            _hasPath = Svc.PluginInterface.GetIpcSubscriber<uint, bool>("AutoDuty.ContentHasPath");
            _pushOverrides = Svc.PluginInterface.GetIpcSubscriber<object, bool>("AutoDuty.PushConfigOverrides");
            _popOverrides = Svc.PluginInterface.GetIpcSubscriber<bool>("AutoDuty.PopConfigOverrides");
            _run = Svc.PluginInterface.GetIpcSubscriber<uint, int, bool, object>("AutoDuty.Run");
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] AutoDuty IPC not available yet.");
        }
    }
}
