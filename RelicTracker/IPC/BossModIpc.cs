using ECommons.EzIpcManager;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

// SetActive replaces the active presets, so the player's list is put back afterwards.
internal static class BossModIpc
{
    private const string InternalName = "BossMod";
    public const string FatePreset = "Reliquary - FATE";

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

    static BossModIpc() => EzIPC.Init(typeof(BossModIpc), InternalName, SafeWrapper.AnyException);

    public static bool IsEnabled => IpcGate.IsLoaded(InternalName);

    public static bool IsReady => IpcGate.HasFunction("BossMod.Presets.SetActive");

    public static bool TryActivateFatePreset(out string? error)
    {
        error = null;
        if (!IsReady)
        {
            error = IntegrationsStrings.BossModIsntLoaded;
            return false;
        }

        if (!_active)
        {
            _wasForceDisabled = GetForceDisabled();
            _before = _wasForceDisabled ? [] : [.. (GetActiveList() ?? []).Where(name => name != FatePreset)];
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

    public static void DeactivateFatePreset()
    {
        if (!_active)
        {
            return;
        }

        _active = false;
        if (GetActiveList()?.Contains(FatePreset) == true)
        {
            if (_wasForceDisabled)
            {
                SetForceDisabled();
            }
            else if (!SetActiveList(_before))
            {
                // One preset deleted meanwhile refuses the whole list, so the others are turned back on one by one.
                Deactivate(FatePreset);
                _before.ForEach(name => ActivateAlso(name));
            }
        }

        // Boss Mod saves every preset it is given.
        Delete(FatePreset);
        _created = false;
    }

    // Boss Mod can be set to drop its presets whenever combat ends. A player who force-disables it keeps it off.
    public static void KeepFatePreset()
    {
        if (_active && GetActiveList() is { Count: 0 })
        {
            SetActive(FatePreset);
        }
    }

    private static bool Activate()
    {
        var preset = Path.Combine(BundledData.DirectoryPath, "bossmod_fate_preset.json");
        _created = _created || (File.Exists(preset) && Create(File.ReadAllText(preset), true));
        return _created && SetActive(FatePreset);
    }
}
