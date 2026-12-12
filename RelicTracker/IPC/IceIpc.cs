using ECommons.EzIpcManager;
using ECommons.Reflection;
using RelicTracker.Resources;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

// Ice's Cosmic Exploration: a relic run takes one class to one tool stage, Researchingway turn-in included.
internal static class IceIpc
{
    private const string InternalName = "ICE";
    public const int ApiVersion = 1;

    [EzIPC("ApiVersion")] private static Func<int> Version { get; set; } = null!;
    [EzIPC] private static Func<uint, int, uint, bool> StartRelicRun { get; set; } = null!;
    [EzIPC] private static Func<string?> RelicRunStatus { get; set; } = null!;
    [EzIPC] private static Action StopRelicRun { get; set; } = null!;
    private static bool _ours;

    static IceIpc() => EzIPC.Init(typeof(IceIpc), InternalName, SafeWrapper.AnyException);

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    // An ICE without the relic-run calls (older, or a newer breaking one) counts as missing.
    public static bool IsReady => Version() == ApiVersion;

    public static bool TryStartRelicRun(uint job, int targetStage, uint battleJob, out string? error)
    {
        _ours = IsReady && StartRelicRun(job, targetStage, battleJob);
        error = _ours ? null : IsReady ? Loc.Format(IntegrationsStrings.IceRefusedTheRun, Status() ?? string.Empty) : IntegrationsStrings.IceIsntLoaded;
        return _ours;
    }

    // "Idle", "Running", "Done" or "Stopped: reason".
    public static string? Status() => IsReady ? RelicRunStatus() : null;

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
        if (_ours)
        {
            _ours = false;
            StopRelicRun();
        }
    }
}
