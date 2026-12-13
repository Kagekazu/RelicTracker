using Dalamud.Plugin.Ipc;

namespace RelicTracker.IPC;

internal static class IpcGate
{
    private static readonly Dictionary<string, ICallGateSubscriber<object>> Gates = [];

    public static bool IsInstalled(string internalName) => Svc.PluginInterface.InstalledPlugins.Any(plugin => plugin.InternalName == internalName);

    public static bool IsLoaded(string internalName) => Svc.PluginInterface.InstalledPlugins.Any(plugin => plugin.InternalName == internalName && plugin.IsLoaded);

    // A call through EzIPC returns an empty answer when the other plugin doesn't offer it; this tells the two apart.
    public static bool HasFunction(string name) =>
        (Gates.TryGetValue(name, out var gate) ? gate : Gates[name] = Svc.PluginInterface.GetIpcSubscriber<object>(name)).HasFunction;
}
