using ECommons.EzIpcManager;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

// One run of one dungeon through temporary overrides, so the player's AutoDuty settings stay as they were.
internal static class AutoDutyIpc
{
    private const string InternalName = "AutoDuty";

    [EzIPC] private static Action<uint, int, bool> Run { get; set; } = null!;
    [EzIPC] private static Action Stop { get; set; } = null!;
    [EzIPC(wrapper: SafeWrapper.None)] private static Func<bool> IsStopped { get; set; } = null!;
    [EzIPC] private static Func<uint, bool> ContentHasPath { get; set; } = null!;
    [EzIPC] private static Func<object, bool> PushConfigOverrides { get; set; } = null!;
    [EzIPC] private static Func<bool> PopConfigOverrides { get; set; } = null!;
    private static bool _ours;
    private static (DateTime Written, ulong Character, int? Percent) _repair;

    static AutoDutyIpc() => EzIPC.Init(typeof(AutoDutyIpc), InternalName, SafeWrapper.AnyException);

    public static bool IsEnabled => IpcGate.IsLoaded(InternalName);

    public static bool IsReady => IpcGate.HasFunction("AutoDuty.PushConfigOverrides");

    public static bool HasPath(uint territory) => IsReady && ContentHasPath(territory);

    // Modes are AutoDuty's DutyMode names (Support, Regular, Trial, Raid); unsynced turns on an unrestricted party (no strangers).
    public static bool TryRun(uint territory, string mode, bool unsynced, out string? error)
    {
        error = null;
        if (!IsReady)
        {
            error = IntegrationsStrings.AutoDutyIsntLoaded;
            return false;
        }

        Dictionary<string, string> overrides = new()
        {
            ["Meta.AutoDutyModeEnum"] = "Looping",
            ["Meta.DutyModeEnum"] = mode,
            ["Meta.Unsynced"] = unsynced ? "true" : "false",
            ["Meta.LoopTimes"] = "1",
            ["DutyConfig.AutoExitDuty"] = "true",
            ["DutyConfig.LootTreasure"] = "false",
        };
        if (!PushConfigOverrides(overrides))
        {
            error = IntegrationsStrings.AutoDutyDidntStart;
            return false;
        }

        // loops 0 keeps the player's loop count; bareMode skips their end-of-run actions (logout and the like).
        Run(territory, 0, true);
        _ours = IsActive();
        if (!_ours)
        {
            PopConfigOverrides();
            error = IntegrationsStrings.AutoDutyDidntStart;
        }

        return _ours;
    }

    public static bool IsRunningOurs()
    {
        _ours = _ours && IsActive();
        return _ours;
    }

    // Stop isn't owner-scoped, so only for our run; stopping also pops the overrides.
    public static void StopOurs()
    {
        if (_ours)
        {
            _ours = false;
            Stop();
        }
    }

    // Our runs skip the player's own actions, repairs included. Null when they don't have AutoDuty repair.
    public static int? RepairPercent(ulong character)
    {
        try
        {
            var settings = new FileInfo(Path.Combine(Svc.PluginInterface.ConfigFile.DirectoryName ?? string.Empty, InternalName, "AutoDutyConfigV2.json"));
            if (!IsReady || !settings.Exists)
            {
                return null;
            }

            if (_repair.Written != settings.LastWriteTimeUtc || _repair.Character != character)
            {
                _repair = (settings.LastWriteTimeUtc, character, AutoDutySettings.RepairPercent(File.ReadAllText(settings.FullName), character));
            }

            return _repair.Percent;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Could not read AutoDuty's repair setting.");
            return null;
        }
    }

    // Repairs the way the player set it up in AutoDuty: by themselves or at an NPC.
    public static bool Repair() => Svc.Commands.ProcessCommand("/autoduty repair");

    public static void StopRepair() => Stop();

    // An empty answer would read as still running.
    private static bool IsActive()
    {
        try
        {
            return IsReady && !IsStopped();
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] AutoDuty.IsStopped failed.");
            return false;
        }
    }
}

internal static class AutoDutySettings
{
    public static int? RepairPercent(string settings, ulong character)
    {
        using var json = JsonDocument.Parse(settings);
        var profiles = json.RootElement.GetProperty("profileData").EnumerateArray().ToArray();
        var standard = json.RootElement.GetProperty("DefaultConfigName").GetString();
        var mine = profiles.Where(profile => profile.GetProperty("CIDs").EnumerateArray().Any(id => id.GetUInt64() == character))
            .Concat(profiles.Where(profile => profile.GetProperty("Name").GetString() == standard)).Take(1);
        return mine.SelectMany(profile => new[] { "Pre", "Between" }.Select(part => profile.GetProperty("Config").GetProperty("Loop").GetProperty(part)))
            .Where(part => part.GetProperty("Enabled").GetBoolean())
            .SelectMany(part => part.GetProperty("Actions").EnumerateArray())
            .Where(action => action.GetProperty("$type").GetString()!.Contains(".RepairLoopActionConfig,", StringComparison.Ordinal) && action.GetProperty("Enabled").GetBoolean())
            .Select(action => (int?)action.GetProperty("AutoRepairPct").GetInt32())
            .FirstOrDefault();
    }
}
