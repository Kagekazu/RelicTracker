using Dalamud.Plugin.Ipc;
using ECommons.Reflection;

namespace RelicTracker.IPC;

internal static class TextAdvanceIpc
{
    private const string InternalName = "TextAdvance";
    private const string Owner = "Reliquary";

    private static ICallGateSubscriber<string, ExternalTerritoryConfig, bool>? _enable;
    private static ICallGateSubscriber<string, bool>? _disable;
    private static ICallGateSubscriber<bool>? _isPaused;
    private static bool _holding;
    private static long _retryReleaseAt;

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    // Fills and hands over the game's hand-in window; only while this plugin holds it.
    public static bool TryTakeHandIn(bool skipTalk = false)
    {
        if (!IsEnabled)
        {
            return false;
        }

        try
        {
            _enable ??= Svc.PluginInterface.GetIpcSubscriber<string, ExternalTerritoryConfig, bool>("TextAdvance.EnableExternalControl");
            if (IsPaused())
            {
                return false;
            }

            _retryReleaseAt = 0;
            _holding = _enable.InvokeFunc(Owner, new()
            {
                EnableQuestAccept = false,
                EnableQuestComplete = false,
                EnableRewardPick = false,
                EnableRequestHandin = true,
                EnableRequestFill = true,
                EnableAutoInteract = false,
                EnableTalkSkip = skipTalk ? true : null,
            });
            return _holding;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] TextAdvance.EnableExternalControl failed.");
            return false;
        }
    }

    // Knightshopper and Lifestream pause TextAdvance while they work.
    public static bool IsPaused()
    {
        if (!IsEnabled)
        {
            return false;
        }

        try
        {
            _isPaused ??= Svc.PluginInterface.GetIpcSubscriber<bool>("TextAdvance.IsPaused");
            return _isPaused.InvokeFunc();
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] TextAdvance.IsPaused failed.");
            return false;
        }
    }

    // A failed release keeps the hold, so the next release tries again.
    public static void ReleaseHandIn()
    {
        if (!_holding)
        {
            return;
        }

        try
        {
            _disable ??= Svc.PluginInterface.GetIpcSubscriber<string, bool>("TextAdvance.DisableExternalControl");
            _disable.InvokeFunc(Owner);
            _holding = false;
            _retryReleaseAt = 0;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] TextAdvance.DisableExternalControl failed.");
            _retryReleaseAt = Environment.TickCount64 + 1_000;
        }
    }

    public static void Update()
    {
        if (_retryReleaseAt != 0 && Environment.TickCount64 >= _retryReleaseAt)
        {
            ReleaseHandIn();
        }
    }

    public static void Dispose()
    {
        ReleaseHandIn();
        _enable = null;
        _disable = null;
        _isPaused = null;
    }

    // Field names from TextAdvance's external config (via Questionable); null keeps the player's setting.
    internal sealed class ExternalTerritoryConfig
    {
        public bool? EnableQuestAccept;
        public bool? EnableQuestComplete;
        public bool? EnableRewardPick;
        public bool? EnableRequestHandin;
        public bool? EnableRequestFill;
        public bool? EnableTalkSkip;
        public bool? EnableAutoInteract;
    }
}
