using Dalamud.Plugin.Ipc;
using ECommons.Reflection;
using RelicTracker.Resources;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

internal static class ArtisanIpc
{
    private const string InternalName = "Artisan";
    private static readonly Version MinimumPluginVersion = new(4, 0, 5, 24);
    private const long BindRetryMs = 5_000;

    // Must match Artisan's RelicToolPremadeLists.RelicToolStep ordinals.
    private static readonly Dictionary<string, int> StepOrdinals = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Skysteel +1"] = 1,
        ["Dragonsung"] = 2,
        ["Augmented Dragonsung"] = 3,
        ["Skysung"] = 4,
        ["Skybuilders'"] = 5,
        ["Augmented"] = 6,
        ["Crystalline"] = 7,
        ["Chora-Zoi's"] = 8,
        ["Brilliant"] = 9,
        ["Vrandtic"] = 10,
        ["Lodestar"] = 11,
        ["Supra"] = 12,
        ["Lucis"] = 13,
        ["Resplendent A"] = 14,
        ["Resplendent B"] = 15,
        ["Resplendent C"] = 16,
        ["Zodiac"] = 17,
        ["Umbrae"] = 18,
        ["Obscurum"] = 19,
        ["Eclipticum"] = 20,
        ["Anima"] = 21,
        ["Relic"] = 22,
    };

    // Artisan's AllClassesSlot: weapon-step lists mix crafter classes. Tool lists use the class slot 0-7.
    public const int AllClassesSlot = 8;

    // Resplendent Material B / C item IDs run CRP..CUL, so add the craft slot.
    private const uint ResplendentMaterialB = 33194;
    private const uint ResplendentMaterialC = 33202;

    private static Func<int, int, int>? _getRelicToolListId;
    private static ICallGateSubscriber<int, uint, uint>? _relicListGate;
    private static ICallGateSubscriber<int, object>? _startListById;
    private static ICallGateSubscriber<bool>? _isBusy;
    private static ICallGateSubscriber<bool>? _isListPaused;
    private static ICallGateSubscriber<bool>? _getStopRequest;
    private static bool _ipcBound;
    private static bool _loggedBindFailure;
    private static long _lastBindAttemptTick;

    public static bool IsInstalled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true)
        || Svc.PluginInterface.InstalledPlugins.Any(plugin => plugin.InternalName == InternalName);

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    public static bool SupportsRelicToolLists
    {
        get
        {
            EnsureBound();
            return _ipcBound;
        }
    }

    public static void Init() => EnsureBound();

    // Artisan's weapon lists are per job only on the Zodiac Relic step. Elsewhere a job slot can collide with a tool
    // list (slot 8 is SCH's Relic list, and "Augmented" is also a Splendorous tool step).
    public static bool IsPerJobStep(string stepName) => string.Equals(stepName, "Relic", StringComparison.OrdinalIgnoreCase);

    public static void Dispose()
    {
        _getRelicToolListId = null;
        _relicListGate = null;
        _startListById = null;
        _isBusy = null;
        _isListPaused = null;
        _getStopRequest = null;
        _ipcBound = false;
        _loggedBindFailure = false;
        _lastBindAttemptTick = 0;
    }

    // Resplendent is a craft -> turn-in chain: pick the component tier from bags, C then B then A.
    public static string ArtisanStepFor(string stepName, int craftSlot, Func<uint, uint> bagCount)
    {
        if (!string.Equals(stepName, "Resplendent", StringComparison.OrdinalIgnoreCase) || craftSlot is < 0 or > 7)
        {
            return stepName;
        }

        if (bagCount(ResplendentMaterialC + (uint)craftSlot) >= 2)
        {
            return "Resplendent C";
        }

        return bagCount(ResplendentMaterialB + (uint)craftSlot) >= 2 ? "Resplendent B" : "Resplendent A";
    }

    public static bool TryGetRelicToolListId(string stepName, int craftSlot, out int listId)
    {
        listId = 0;
        if (!StepOrdinals.TryGetValue(stepName, out int stepOrdinal))
        {
            return false;
        }

        if (!SupportsRelicToolLists || _getRelicToolListId == null)
        {
            return false;
        }

        try
        {
            listId = _getRelicToolListId(stepOrdinal, craftSlot);
            return listId != 0;
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[RelicTracker] Artisan.GetRelicToolListId failed for {Step} ({Ordinal}) slot {Slot}", stepName, stepOrdinal, craftSlot);
            return false;
        }
    }

    public static bool TryStartRelicToolList(string stepName, int craftSlot, out string? error)
    {
        error = null;
        if (!TryGetRelicToolListId(stepName, craftSlot, out int listId))
        {
            error = IntegrationsStrings.NoArtisanPremadeListForThisStep;
            return false;
        }

        if (IsBusy())
        {
            error = IntegrationsStrings.ArtisanIsAlreadyCrafting;
            return false;
        }

        if (_startListById == null)
        {
            error = IntegrationsStrings.ArtisanIsntReadyReloadOrUpdateItInXlplugins;
            return false;
        }

        try
        {
            _startListById.InvokeAction(listId);
            return true;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[RelicTracker] Artisan.StartListById failed.");
            error = IntegrationsStrings.ArtisanDidntStartTheListTryAgain;
            return false;
        }
    }

    public static bool IsBusy()
    {
        if (!SupportsRelicToolLists || _isBusy == null)
        {
            return false;
        }

        try
        {
            return _isBusy.InvokeFunc();
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[RelicTracker] Artisan.IsBusy failed.");
            return false;
        }
    }

    // Artisan pauses a running list itself on errors and IsBusy stays true while it waits for the player.
    public static bool IsListHalted()
    {
        if (!SupportsRelicToolLists)
        {
            return false;
        }

        try
        {
            return _isListPaused?.InvokeFunc() == true || (_getStopRequest?.InvokeFunc() == true && _isBusy?.InvokeFunc() == true);
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[RelicTracker] Artisan pause check failed.");
            return false;
        }
    }

    public static bool IsCrafting() => IsBusy() && !IsListHalted();

    private static void EnsureBound()
    {
        if (_ipcBound)
        {
            if (_relicListGate?.HasFunction == true)
            {
                return;
            }

            // Artisan was disabled or unloaded. Drop the subscribers too: a reload can bring new gates.
            Dispose();
            Svc.Log.Information("[RelicTracker] Artisan IPC gone.");
        }

        long now = Environment.TickCount64;
        if (_lastBindAttemptTick != 0 && now - _lastBindAttemptTick < BindRetryMs)
        {
            return;
        }

        _lastBindAttemptTick = now;

        if (!IsEnabled || !Svc.PluginInterface.InstalledPlugins.Any(
            plugin => plugin.InternalName == InternalName && plugin.Version >= MinimumPluginVersion))
        {
            return;
        }

        try
        {
            _getRelicToolListId ??= BindRelicToolListIdLookup();
            _startListById ??= Svc.PluginInterface.GetIpcSubscriber<int, object>("Artisan.StartListById");
            _isBusy ??= Svc.PluginInterface.GetIpcSubscriber<bool>("Artisan.IsBusy");
            _isListPaused ??= Svc.PluginInterface.GetIpcSubscriber<bool>("Artisan.IsListPaused");
            _getStopRequest ??= Svc.PluginInterface.GetIpcSubscriber<bool>("Artisan.GetStopRequest");

            if (_getRelicToolListId == null)
            {
                return;
            }

            _ipcBound = true;
            _loggedBindFailure = false;
            Svc.Log.Information("[RelicTracker] Artisan IPC ready.");
        }
        catch (Exception ex)
        {
            if (!_loggedBindFailure)
            {
                Svc.Log.Debug(ex, "[RelicTracker] Artisan IPC not available yet.");
                _loggedBindFailure = true;
            }
        }
    }

    private static Func<int, int, int>? BindRelicToolListIdLookup()
    {
        var current = Svc.PluginInterface.GetIpcSubscriber<int, uint, uint>("Artisan.GetRelicToolListId");
        _relicListGate = current;
        if (!current.HasFunction)
        {
            return null;
        }

        _ = current.InvokeFunc(0, 0u);
        return (step, slot) => (int)current.InvokeFunc(step, (uint)slot);
    }
}
