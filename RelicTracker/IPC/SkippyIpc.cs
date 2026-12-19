using ECommons.EzIpcManager;

namespace RelicTracker.IPC;

internal static class SkippyIpc
{
    private const string InternalName = "Skippy";

    [EzIPC] private static Func<Dictionary<string, bool>?> GetConfig { get; set; } = null!;

    static SkippyIpc() => EzIPC.Init(typeof(SkippyIpc), InternalName, SafeWrapper.AnyException);

    // SkipCutscene is the other skip plugin AutoDuty counts; it has no IPC.
    public static bool PraetoriumSkipped => IpcGate.IsLoaded("SkipCutscene")
        || (IpcGate.IsLoaded(InternalName) && GetConfig() is { } settings
            && settings.GetValueOrDefault("IsEnabled") && settings.GetValueOrDefault("SkipMSQRoulette") && !settings.GetValueOrDefault("ExemptPrae"));
}
