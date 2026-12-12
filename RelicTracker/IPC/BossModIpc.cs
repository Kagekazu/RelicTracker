using Dalamud.Plugin.Ipc;
using ECommons.Reflection;

namespace RelicTracker.IPC;

// SetActive replaces the active presets, so the player's list is put back afterwards.
internal static class BossModIpc
{
    private const string InternalName = "BossMod";
    public const string FatePreset = "Reliquary - FATE";

    private static ICallGateSubscriber<string, bool, bool>? _create;
    private static ICallGateSubscriber<string, bool>? _setActive;
    private static ICallGateSubscriber<List<string>>? _getActiveList;
    private static ICallGateSubscriber<List<string>, bool>? _setActiveList;
    private static ICallGateSubscriber<string, bool>? _deactivate;
    private static List<string> _before = [];
    private static bool _created;
    private static bool _active;

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    public static bool IsReady
    {
        get
        {
            Bind();
            return _setActive?.HasFunction == true && _create?.HasFunction == true;
        }
    }

    public static bool TryActivateFatePreset(out string? error)
    {
        error = null;
        if (!IsReady)
        {
            error = Resources.Integrations.IntegrationsStrings.BossModIsntLoaded;
            return false;
        }

        try
        {
            if (!_active)
            {
                _before = (_getActiveList?.InvokeFunc() ?? []).Where(n => n != FatePreset).ToList();
            }

            _active = EnsureCreated() && _setActive!.InvokeFunc(FatePreset);
            if (!_active)
            {
                _created = false;
                _active = EnsureCreated() && _setActive!.InvokeFunc(FatePreset);
            }

            if (!_active)
            {
                error = Resources.Integrations.IntegrationsStrings.BossModRefusedThePreset;
            }

            return _active;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Boss Mod preset setup failed.");
            error = Resources.Integrations.IntegrationsStrings.BossModRefusedThePreset;
            return false;
        }
    }

    public static void DeactivateFatePreset()
    {
        if (!_active)
        {
            return;
        }

        _active = false;
        try
        {
            if (_getActiveList?.InvokeFunc()?.Contains(FatePreset) != true)
            {
                return;
            }

            if (_setActiveList?.InvokeFunc(_before) != true)
            {
                _deactivate?.InvokeFunc(FatePreset);
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] Boss Mod preset restore failed.");
        }
    }

    private static bool EnsureCreated()
    {
        if (!_created)
        {
            var json = File.ReadAllText(Path.Combine(BundledData.DirectoryPath, "bossmod_fate_preset.json"));
            _created = _create!.InvokeFunc(json, true);
        }

        return _created;
    }

    public static void Dispose()
    {
        DeactivateFatePreset();
        _create = null;
        _setActive = null;
        _getActiveList = null;
        _setActiveList = null;
        _deactivate = null;
        _created = false;
    }

    private static void Bind()
    {
        if (_setActive != null || !IsEnabled)
        {
            return;
        }

        try
        {
            _create = Svc.PluginInterface.GetIpcSubscriber<string, bool, bool>("BossMod.Presets.Create");
            _getActiveList = Svc.PluginInterface.GetIpcSubscriber<List<string>>("BossMod.Presets.GetActiveList");
            _setActiveList = Svc.PluginInterface.GetIpcSubscriber<List<string>, bool>("BossMod.Presets.SetActiveList");
            _deactivate = Svc.PluginInterface.GetIpcSubscriber<string, bool>("BossMod.Presets.Deactivate");
            _setActive = Svc.PluginInterface.GetIpcSubscriber<string, bool>("BossMod.Presets.SetActive");
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] Boss Mod IPC not available yet.");
        }
    }
}
