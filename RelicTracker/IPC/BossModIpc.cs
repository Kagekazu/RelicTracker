using Dalamud.Plugin.Ipc;
using ECommons.Reflection;

namespace RelicTracker.IPC;

// SetActive replaces the active presets; only Reliquary's own preset is ever cleared.
internal static class BossModIpc
{
    private const string InternalName = "BossMod";
    public const string FatePreset = "Reliquary - FATE";

    private static ICallGateSubscriber<string, bool, bool>? _create;
    private static ICallGateSubscriber<string, bool>? _setActive;
    private static ICallGateSubscriber<string?>? _getActive;
    private static ICallGateSubscriber<bool>? _clearActive;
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
            if (!_created)
            {
                var json = File.ReadAllText(Path.Combine(BundledData.DirectoryPath, "bossmod_fate_preset.json"));
                _created = _create!.InvokeFunc(json, true);
            }

            _active = _created && _setActive!.InvokeFunc(FatePreset);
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
            if (_getActive?.InvokeFunc() == FatePreset)
            {
                _clearActive?.InvokeFunc();
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] Boss Mod ClearActive failed.");
        }
    }

    public static void Dispose()
    {
        DeactivateFatePreset();
        _create = null;
        _setActive = null;
        _getActive = null;
        _clearActive = null;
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
            _getActive = Svc.PluginInterface.GetIpcSubscriber<string?>("BossMod.Presets.GetActive");
            _clearActive = Svc.PluginInterface.GetIpcSubscriber<bool>("BossMod.Presets.ClearActive");
            _setActive = Svc.PluginInterface.GetIpcSubscriber<string, bool>("BossMod.Presets.SetActive");
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] Boss Mod IPC not available yet.");
        }
    }
}
