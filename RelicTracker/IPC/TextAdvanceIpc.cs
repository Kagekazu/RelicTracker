using Dalamud.Plugin.Ipc;
using ECommons.Reflection;

namespace RelicTracker.IPC;

internal static class TextAdvanceIpc
{
    private const string InternalName = "TextAdvance";
    private const string Owner = "Reliquary";

    private static ICallGateSubscriber<string, ExternalTerritoryConfig, bool>? _enable;
    private static ICallGateSubscriber<string, bool>? _disable;
    private static ICallGateSubscriber<bool>? _isInExternalControl;
    private static bool _holding;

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
            _isInExternalControl ??= Svc.PluginInterface.GetIpcSubscriber<bool>("TextAdvance.IsInExternalControl");
            _enable ??= Svc.PluginInterface.GetIpcSubscriber<string, ExternalTerritoryConfig, bool>("TextAdvance.EnableExternalControl");
            if (_isInExternalControl.InvokeFunc())
            {
                return false;
            }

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

    public static void ReleaseHandIn()
    {
        if (!_holding)
        {
            return;
        }

        _holding = false;
        try
        {
            _disable ??= Svc.PluginInterface.GetIpcSubscriber<string, bool>("TextAdvance.DisableExternalControl");
            _disable.InvokeFunc(Owner);
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] TextAdvance.DisableExternalControl failed.");
        }
    }

    public static void Dispose()
    {
        ReleaseHandIn();
        _enable = null;
        _disable = null;
        _isInExternalControl = null;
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
