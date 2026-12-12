using ECommons.EzIpcManager;
using ECommons.Reflection;

namespace RelicTracker.IPC;

internal static class TextAdvanceIpc
{
    private const string InternalName = "TextAdvance";
    private const string Owner = "Reliquary";

    [EzIPC] private static Func<string, ExternalTerritoryConfig, bool> EnableExternalControl { get; set; } = null!;
    [EzIPC] private static Func<string, bool> DisableExternalControl { get; set; } = null!;
    [EzIPC("IsPaused")] private static Func<bool> Paused { get; set; } = null!;
    private static bool _holding;
    private static long _retryReleaseAt;

    static TextAdvanceIpc() => EzIPC.Init(typeof(TextAdvanceIpc), InternalName, SafeWrapper.AnyException);

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    // Fills and hands over the game's hand-in window; only while this plugin holds it.
    public static bool TryTakeHandIn(bool skipTalk = false)
    {
        if (IsPaused())
        {
            return false;
        }

        _retryReleaseAt = 0;
        _holding = EnableExternalControl(Owner, new()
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

    // Knightshopper and Lifestream pause TextAdvance while they work.
    public static bool IsPaused() => Paused();

    // A failed release keeps the hold and tries again; a TextAdvance that is gone holds nothing.
    public static void ReleaseHandIn()
    {
        if (_holding)
        {
            _holding = !DisableExternalControl(Owner) && IsEnabled;
            _retryReleaseAt = _holding ? Environment.TickCount64 + 1_000 : 0;
        }
    }

    public static void Update()
    {
        if (_retryReleaseAt != 0 && Environment.TickCount64 >= _retryReleaseAt)
        {
            ReleaseHandIn();
        }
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
