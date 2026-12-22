using System.Threading;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using ECommons;
using ECommons.EzIpcManager;
using RelicTracker.IPC;
namespace RelicTracker;

public sealed class RelicTrackerPlugin(IDalamudPluginInterface pluginInterface) : IAsyncDalamudPlugin
{
    private static readonly string[] CommandNames = ["/reliquary", "/relictracker", "/rtracker"];

    private static readonly Dictionary<string, long> IpcErrorLoggedAt = [];

    private readonly FfxivCollectService ffxivCollect = new();
    private readonly RelicCatalog relicCatalog = new();
    private readonly RelicDataService relicData = new();
    private readonly WindowSystem windowSystem = new("RelicTracker");

    private RelicContextMenu? contextMenu;
    private bool ecommonsInitialized;
    private PluginUI? pluginUi;

    public Configuration Configuration { get; private set; } = null!;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ECommonsMain.Init(pluginInterface, this);
        ecommonsInitialized = true;
        try
        {
            Load(cancellationToken);
        }
        catch
        {
            // Dalamud doesn't dispose a plugin whose load failed.
            await DisposeAsync();
            throw;
        }
    }

    private void Load(CancellationToken cancellationToken)
    {
        EzIPC.OnSafeInvocationException += LogIpcError;

        Configuration = Svc.PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Configuration.Initialize(Svc.PluginInterface);
        Resources.Localization.Init(Configuration);

        relicData.Load();
        relicCatalog.Load();
        cancellationToken.ThrowIfCancellationRequested();
        relicCatalog.LinkCosmicStages();
        ArmorShopResolver.Apply(relicData, relicCatalog);
        cancellationToken.ThrowIfCancellationRequested();

        pluginUi = new(Configuration, relicData, relicCatalog, ffxivCollect);
        windowSystem.AddWindow(pluginUi);
        windowSystem.AddWindow(pluginUi.RunnerWindow);
        contextMenu = new RelicContextMenu(pluginUi, new RelicItemNavigationIndex(relicData, relicCatalog));

        Svc.ClientState.Login += pluginUi.OnCharacterChanged;
        Svc.ClientState.Logout += pluginUi.OnCharacterLoggedOut;
        Svc.GameInventory.InventoryChanged += pluginUi.OnInventoryChanged;
        Resources.Localization.Changed += pluginUi.OnLanguageChanged;
        Svc.Framework.Update += pluginUi.OnFrameworkUpdate;
#if DEBUG
        LeveRecorder.Start();
#endif

        foreach (var commandName in CommandNames)
        {
            Svc.Commands.AddHandler(commandName, new(OnCommand)
            {
                HelpMessage = "Open or close Reliquary",
                ShowInHelp = commandName == CommandNames[0]
            });
        }

        Svc.PluginInterface.UiBuilder.Draw += windowSystem.Draw;
        Svc.PluginInterface.UiBuilder.OpenConfigUi += OpenSetup;
        Svc.PluginInterface.UiBuilder.OpenMainUi += ToggleUi;

        Svc.Log.Information("Loaded {Name} (data {Version}).", Svc.PluginInterface.Manifest.Name, relicData.Manifest.SheetVersion);
    }

    // Dalamud calls this off the main thread, but stopping a run touches game windows and other plugins.
    public async ValueTask DisposeAsync()
    {
        if (ecommonsInitialized)
        {
            ecommonsInitialized = false;
            await Svc.Framework.RunOnFrameworkThread(Unload);
        }
    }

    private void Unload()
    {
        if (pluginUi is not null)
        {
            Svc.ClientState.Login -= pluginUi.OnCharacterChanged;
            Svc.ClientState.Logout -= pluginUi.OnCharacterLoggedOut;
            Svc.GameInventory.InventoryChanged -= pluginUi.OnInventoryChanged;
            Resources.Localization.Changed -= pluginUi.OnLanguageChanged;
            Svc.Framework.Update -= pluginUi.OnFrameworkUpdate;
            pluginUi.StopStepRunner();
            try
            {
                Configuration.PersistIfDirty();
            }
            catch (Exception ex)
            {
                Svc.Log.Warning(ex, "[Reliquary] Could not save settings while unloading.");
            }
        }

#if DEBUG
        LeveRecorder.Stop();
#endif
        contextMenu?.Dispose();
        foreach (var commandName in CommandNames)
        {
            Svc.Commands.RemoveHandler(commandName);
        }

        Svc.PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        Svc.PluginInterface.UiBuilder.OpenConfigUi -= OpenSetup;
        Svc.PluginInterface.UiBuilder.OpenMainUi -= ToggleUi;
        windowSystem.RemoveAllWindows();
        WahToolsIpc.Dispose();
        QuestionableIpc.StopOurs();
        MappingTheRealmIpc.StopOurs();
        RetainerHelpersPause.Release();
        YesAlreadyPause.Set(false);
        BossModIpc.DeactivatePreset();
        BocchiIpc.StopOurs();
        AutoDutyIpc.StopOurs();
        IceIpc.StopOurs();
        EzIPC.OnSafeInvocationException -= LogIpcError;
        Resources.Localization.Dispose();
        ECommonsMain.Dispose();
    }

    private static void LogIpcError(Exception ex)
    {
        var now = Environment.TickCount64;
        if (!IpcErrorLoggedAt.TryGetValue(ex.Message, out var loggedAt) || now - loggedAt > 60_000)
        {
            IpcErrorLoggedAt[ex.Message] = now;
            Svc.Log.Warning(ex, "[Reliquary] A helper plugin's call failed.");
        }
    }

    private void OnCommand(string command, string args)
    {
#if DEBUG
        if (args.Split(' ', StringSplitOptions.RemoveEmptyEntries) is ["leve", var id] && uint.TryParse(id, out var leve))
        {
            pluginUi!.ForceLeve(leve);
            return;
        }
#endif
        ToggleUi();
    }

    private void ToggleUi() => pluginUi!.IsOpen = !pluginUi.IsOpen;

    private void OpenSetup() => pluginUi!.OpenSetup();
}
