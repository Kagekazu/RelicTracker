using ECommons.EzIpcManager;
using ECommons.Reflection;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

// Stop only ends a farm Reliquary started; BOCCHI also ignores it for the player's own runs.
internal static class BocchiIpc
{
    private const string InternalName = "BOCCHI";
    public const int ApiVersion = 1;

    [EzIPC("ApiVersion")] private static Func<int> Version { get; set; } = null!;
    [EzIPC("RelicFarm.IsReady")] private static Func<bool> FarmReady { get; set; } = null!;
    [EzIPC("RelicFarm.Start")] private static Func<uint[], uint[], bool> Start { get; set; } = null!;
    [EzIPC("RelicFarm.Stop")] private static Action Stop { get; set; } = null!;
    [EzIPC("RelicFarm.IsRunning")] private static Func<bool> Running { get; set; } = null!;
    private static bool _farming;

    static BocchiIpc() => EzIPC.Init(typeof(BocchiIpc), InternalName, SafeWrapper.AnyException);

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    // A BOCCHI without this API (older, or a newer breaking one) counts as missing.
    public static bool IsReady => Version() == ApiVersion;

    public static bool CanFarmHere() => IsReady && FarmReady();

    public static bool TryStartFarm(uint[] fates, uint[] criticalEncounters, out string? error)
    {
        _farming = IsReady && Start(fates, criticalEncounters);
        error = _farming ? null : IsReady ? IntegrationsStrings.BocchiDidntStartTheFarm : IntegrationsStrings.BocchiIsntLoaded;
        return _farming;
    }

    public static bool IsFarming() => IsReady && Running();

    public static void StopOurs()
    {
        if (_farming)
        {
            _farming = false;
            Stop();
        }
    }
}
