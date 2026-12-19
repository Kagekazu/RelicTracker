using ECommons.EzIpcManager;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

// SetActive replaces the active presets, so the player's list is put back afterwards.
internal static class BossModIpc
{
    private const string InternalName = "BossMod";
    public const string FatePreset = "Reliquary - FATE";
    public const string LevePreset = "Reliquary - Leve";

    [EzIPC("Presets.Create")] private static Func<string, bool, bool> Create { get; set; } = null!;
    [EzIPC("Presets.SetActive")] private static Func<string, bool> SetActive { get; set; } = null!;
    [EzIPC("Presets.GetActiveList")] private static Func<List<string>?> GetActiveList { get; set; } = null!;
    [EzIPC("Presets.SetActiveList")] private static Func<List<string>, bool> SetActiveList { get; set; } = null!;
    [EzIPC("Presets.Activate")] private static Func<string, bool> ActivateAlso { get; set; } = null!;
    [EzIPC("Presets.GetForceDisabled")] private static Func<bool> GetForceDisabled { get; set; } = null!;
    [EzIPC("Presets.SetForceDisabled")] private static Func<bool> SetForceDisabled { get; set; } = null!;
    [EzIPC("Presets.Deactivate")] private static Func<string, bool> Deactivate { get; set; } = null!;
    [EzIPC("Presets.Delete")] private static Func<string, bool> Delete { get; set; } = null!;
    private static List<string> _before = [];
    private static bool _wasForceDisabled;
    private static bool _created;
    private static bool _active;
    private static bool _paused;
    private static string _preset = FatePreset;

    static BossModIpc() => EzIPC.Init(typeof(BossModIpc), InternalName, SafeWrapper.AnyException);

    public static bool IsEnabled => IpcGate.IsLoaded(InternalName);

    // Boss Mod Reborn answers the same IPC names, so with it loaded the calls could reach Reborn.
    public static bool IsReady => IsEnabled && !IpcGate.IsLoaded("BossModReborn") && IpcGate.HasFunction("BossMod.Presets.SetActive");

    public static bool TryActivateFatePreset(out string? error) => TryActivate(FatePreset, out error);

    public static bool TryActivateLevePreset(out string? error) => TryActivate(LevePreset, out error);

    private static bool TryActivate(string preset, out string? error)
    {
        error = null;
        if (!IsReady)
        {
            error = IntegrationsStrings.BossModIsntLoaded;
            return false;
        }

        if (_active && _preset != preset)
        {
            DeactivatePreset();
        }

        _preset = preset;
        _paused = false;
        if (!_active)
        {
            _wasForceDisabled = GetForceDisabled();
            _before = _wasForceDisabled ? [] : [.. (GetActiveList() ?? []).Where(name => name != _preset)];
        }

        _active = Activate();
        if (!_active)
        {
            _created = false;
            _active = Activate();
        }

        error = _active ? null : IntegrationsStrings.BossModRefusedThePreset;
        return _active;
    }

    public static void DeactivatePreset()
    {
        if (!_active)
        {
            return;
        }

        _active = false;
        var paused = _paused;
        _paused = false;
        if (GetActiveList() is { } list && (list.Contains(_preset) || (paused && list.Count == 0)))
        {
            if (_wasForceDisabled)
            {
                SetForceDisabled();
            }
            else if (!SetActiveList(_before))
            {
                // One preset deleted meanwhile refuses the whole list, so the others are turned back on one by one.
                Deactivate(_preset);
                _before.ForEach(name => ActivateAlso(name));
            }
        }

        Delete(_preset);
        _created = false;
    }

    public static void PausePreset(bool pause)
    {
        if (pause)
        {
            _paused = _active && Deactivate(_preset);
        }
        else if (_paused)
        {
            _paused = false;
            SetActive(_preset);
        }
    }

    // Boss Mod can be set to drop its presets whenever combat ends. A player who force-disables it keeps it off.
    public static void KeepPreset()
    {
        if (_active && GetActiveList() is { Count: 0 })
        {
            SetActive(_preset);
        }
    }

    private static bool Activate()
    {
        var file = Path.Combine(BundledData.DirectoryPath, _preset == LevePreset ? "bossmod_leve_preset.json" : "bossmod_fate_preset.json");
        _created = _created || (File.Exists(file) && Create(File.ReadAllText(file), true));
        return _created && SetActive(_preset);
    }
}
