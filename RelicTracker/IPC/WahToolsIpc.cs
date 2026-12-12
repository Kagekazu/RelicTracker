using ECommons.EzIpcManager;
using ECommons.Reflection;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

internal static class WahToolsIpc
{
    private const string InternalName = "WahTools";

    [EzIPC("IsBusy")] private static Func<bool> Busy { get; set; } = null!;
    [EzIPC("Feesh.Catch")] private static Func<uint, int, bool> Catch { get; set; } = null!;
    [EzIPC("Feesh.CatchStatus")] private static Func<string?> CatchStatus { get; set; } = null!;
    [EzIPC("Feesh.Stop")] private static Func<bool> StopCatch { get; set; } = null!;
    [EzIPC("Feesh.ReleaseHeldFish")] private static Func<bool> ReleaseHeldFish { get; set; } = null!;
    [EzIPC("Hunter.Hunt")] private static Func<uint, int, bool> Hunt { get; set; } = null!;
    [EzIPC("Hunter.Stop")] private static Func<bool> StopHunt { get; set; } = null!;
    private static bool _catching;
    private static bool _hunting;

    static WahToolsIpc() => EzIPC.Init(typeof(WahToolsIpc), InternalName, SafeWrapper.AnyException);

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    public static bool IsReady => IpcGate.HasFunction("WahTools.Feesh.CatchStatus");

    public static void Dispose()
    {
        if (IsCatching())
        {
            StopOurs();
        }

        ReleaseIfOurs();
        StopOurHunt();
    }

    public static bool TryCatch(uint itemId, uint amount, out string? error)
    {
        var started = Catch(itemId, (int)amount);
        _catching |= started;
        error = started ? null : RefusalText(IntegrationsStrings.WahToolsDidntAcceptThisFish);
        return started;
    }

    // "Idle", "fishing|finishing <progress>", then "done|partial|failed|stopped <progress>".
    public static bool IsBusy() =>
        Busy() || (CatchStatus() is { } status
            && (status.StartsWith("fishing", StringComparison.OrdinalIgnoreCase) || status.StartsWith("finishing", StringComparison.OrdinalIgnoreCase)));

    public static bool IsCatching() => _catching && IsBusy();

    // Hunts in the current zone when the mob lives there, so travel to the right zone first.
    public static bool TryHunt(uint bnpcName, int amount, out string? error)
    {
        _hunting = Hunt(bnpcName, amount);
        error = _hunting ? null : RefusalText(IntegrationsStrings.WahToolsDidntStartTheHunt);
        return _hunting;
    }

    // The after-hunt status text can linger, so WahTools' own busy flag decides.
    public static bool IsHunting()
    {
        _hunting = _hunting && Busy();
        return _hunting;
    }

    // Hunter.Stop ends any hunt, so only for ours.
    public static void StopOurHunt()
    {
        if (_hunting)
        {
            _hunting = false;
            StopHunt();
        }
    }

    // Stop ends every catch WahTools is running, so only send it for ours.
    public static void StopOurs()
    {
        if (_catching)
        {
            StopCatch();
            ReleaseIfOurs();
        }
    }

    public static void ReleaseIfOurs()
    {
        if (_catching)
        {
            _catching = false;
            ReleaseHeldFish();
        }
    }

    private static string RefusalText(string refused) =>
        !IsReady ? IntegrationsStrings.WahToolsIsntLoaded : IsBusy() ? IntegrationsStrings.WahToolsIsAlreadyBusy : refused;
}
