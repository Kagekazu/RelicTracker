using Dalamud.Plugin.Ipc;
using ECommons.Reflection;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

internal static class WahToolsIpc
{
    private const string InternalName = "WahTools";
    private const long BindRetryMs = 5_000;

    private static ICallGateSubscriber<bool>? _isBusy;
    private static ICallGateSubscriber<uint, int, bool>? _catch;
    private static ICallGateSubscriber<string>? _catchStatus;
    private static ICallGateSubscriber<bool>? _stop;
    private static ICallGateSubscriber<bool>? _releaseHeldFish;
    private static ICallGateSubscriber<uint, int, bool>? _hunt;
    private static ICallGateSubscriber<bool>? _huntStop;
    private static long _lastBindAttemptTick;
    private static bool _catching;
    private static bool _hunting;

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    public static bool IsReady => Status() != null;

    public static void Dispose()
    {
        if (IsCatching())
        {
            StopOurs();
        }

        ReleaseIfOurs();
        _isBusy = null;
        _catch = null;
        _catchStatus = null;
        _stop = null;
        _releaseHeldFish = null;
        StopOurHunt();
        _hunt = null;
        _huntStop = null;
        _lastBindAttemptTick = 0;
    }

    public static bool TryCatch(uint itemId, uint amount, out string? error)
    {
        error = null;
        if (!IsReady || _catch == null)
        {
            error = IntegrationsStrings.WahToolsIsntLoaded;
            return false;
        }

        try
        {
            if (_catch.InvokeFunc(itemId, (int)amount))
            {
                _catching = true;
                return true;
            }

            error = IsBusy() ? IntegrationsStrings.WahToolsIsAlreadyBusy : IntegrationsStrings.WahToolsDidntAcceptThisFish;
            return false;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] WahTools.Feesh.Catch failed for {ItemId}.", itemId);
            error = IntegrationsStrings.WahToolsDidntStartFishingTryAgain;
            return false;
        }
    }

    // "Idle", "fishing|finishing <progress>", then "done|partial|failed|stopped <progress>".
    public static bool IsBusy()
    {
        var status = Status();
        if (status is null)
        {
            return false;
        }

        try
        {
            if (_isBusy?.InvokeFunc() == true)
            {
                return true;
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] WahTools.IsBusy failed.");
        }

        return status.StartsWith("fishing", StringComparison.OrdinalIgnoreCase)
            || status.StartsWith("finishing", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsCatching() => _catching && IsBusy();

    // Hunts in the current zone when the mob lives there, so travel to the right zone first.
    public static bool TryHunt(uint bnpcName, int amount, out string? error)
    {
        error = null;
        if (!IsReady || _hunt == null)
        {
            error = IntegrationsStrings.WahToolsIsntLoaded;
            return false;
        }

        try
        {
            _hunting = _hunt.InvokeFunc(bnpcName, amount);
            if (!_hunting)
            {
                error = IsBusy() ? IntegrationsStrings.WahToolsIsAlreadyBusy : IntegrationsStrings.WahToolsDidntStartTheHunt;
            }

            return _hunting;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] WahTools.Hunter.Hunt failed for {BNpcName}.", bnpcName);
            error = IntegrationsStrings.WahToolsDidntStartTheHunt;
            return false;
        }
    }

    public static bool IsHunting()
    {
        try
        {
            // The after-hunt status text can linger, so WahTools' own busy flag decides.
            if (_hunting && _isBusy?.InvokeFunc() != true)
            {
                _hunting = false;
            }

            return _hunting;
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] WahTools.IsBusy failed.");
            return false;
        }
    }

    // Hunter.Stop ends any hunt, so only for ours.
    public static void StopOurHunt()
    {
        if (!_hunting)
        {
            return;
        }

        _hunting = false;
        try
        {
            _huntStop?.InvokeFunc();
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] WahTools.Hunter.Stop failed.");
        }
    }

    // Stop ends every catch WahTools is running, so only send it for ours.
    public static void StopOurs()
    {
        if (!_catching || _stop == null)
        {
            return;
        }

        try
        {
            _stop.InvokeFunc();
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] WahTools.Feesh.Stop failed.");
        }

        ReleaseIfOurs();
    }

    public static void ReleaseIfOurs()
    {
        if (!_catching || _releaseHeldFish == null)
        {
            return;
        }

        _catching = false;
        try
        {
            _releaseHeldFish.InvokeFunc();
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] WahTools.Feesh.ReleaseHeldFish failed.");
        }
    }

    private static string? Status()
    {
        EnsureBound();
        if (_catchStatus == null)
        {
            return null;
        }

        try
        {
            return _catchStatus.InvokeFunc() ?? string.Empty;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void EnsureBound()
    {
        if (_catchStatus != null)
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
            _isBusy = Svc.PluginInterface.GetIpcSubscriber<bool>("WahTools.IsBusy");
            _catch = Svc.PluginInterface.GetIpcSubscriber<uint, int, bool>("WahTools.Feesh.Catch");
            _stop = Svc.PluginInterface.GetIpcSubscriber<bool>("WahTools.Feesh.Stop");
            _releaseHeldFish = Svc.PluginInterface.GetIpcSubscriber<bool>("WahTools.Feesh.ReleaseHeldFish");
            _catchStatus = Svc.PluginInterface.GetIpcSubscriber<string>("WahTools.Feesh.CatchStatus");
            _hunt = Svc.PluginInterface.GetIpcSubscriber<uint, int, bool>("WahTools.Hunter.Hunt");
            _huntStop = Svc.PluginInterface.GetIpcSubscriber<bool>("WahTools.Hunter.Stop");
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] WahTools IPC not available yet.");
        }
    }
}
