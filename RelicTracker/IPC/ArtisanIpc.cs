using ECommons.EzIpcManager;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

internal static class ArtisanIpc
{
    private const string InternalName = "Artisan";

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

    [EzIPC] private static Func<int, uint, uint> GetRelicToolListId { get; set; } = null!;
    [EzIPC(wrapper: SafeWrapper.None)] private static Action<int> StartListById { get; set; } = null!;
    [EzIPC(wrapper: SafeWrapper.None)] private static Action<ushort, int> CraftItem { get; set; } = null!;
    [EzIPC] private static Action<bool> SetEnduranceStatus { get; set; } = null!;
    [EzIPC("IsBusy")] private static Func<bool> Busy { get; set; } = null!;
    private static bool _crafting;
    [EzIPC] private static Func<bool> IsListPaused { get; set; } = null!;
    [EzIPC] private static Func<bool> GetStopRequest { get; set; } = null!;

    static ArtisanIpc() => EzIPC.Init(typeof(ArtisanIpc), InternalName, SafeWrapper.AnyException);

    public static bool IsInstalled => IpcGate.IsInstalled(InternalName);

    public static bool IsEnabled => IpcGate.IsLoaded(InternalName);

    public static bool SupportsRelicToolLists => IpcGate.HasFunction("Artisan.GetRelicToolListId");

    // Elsewhere a job slot can collide with one of Artisan's tool lists (slot 8 is SCH's Relic list).
    public static bool IsPerJobStep(string stepName) => string.Equals(stepName, "Relic", StringComparison.OrdinalIgnoreCase);

    public static bool TryGetRelicToolListId(string stepName, int craftSlot, out int listId)
    {
        listId = StepOrdinals.TryGetValue(stepName, out var step) ? (int)GetRelicToolListId(step, (uint)craftSlot) : 0;
        return listId != 0;
    }

    public static bool TryStartRelicToolList(string stepName, int craftSlot, out string? error)
    {
        error = null;
        if (!TryGetRelicToolListId(stepName, craftSlot, out var listId))
        {
            error = IntegrationsStrings.NoArtisanPremadeListForThisStep;
            return false;
        }

        if (IsBusy())
        {
            error = IntegrationsStrings.ArtisanIsAlreadyCrafting;
            return false;
        }

        // Artisan refuses by throwing, so this one call isn't wrapped.
        try
        {
            StartListById(listId);
            return true;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Artisan.StartListById failed.");
            error = IntegrationsStrings.ArtisanDidntStartTheListTryAgain;
            return false;
        }
    }

    public static bool TryCraft(uint recipe, int amount, out string? error)
    {
        error = null;
        if (IsBusy())
        {
            error = IntegrationsStrings.ArtisanIsAlreadyCrafting;
            return false;
        }

        try
        {
            CraftItem((ushort)recipe, amount);
            _crafting = true;
            return true;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Artisan.CraftItem failed.");
            error = IntegrationsStrings.ArtisanDidntStartTheListTryAgain;
            return false;
        }
    }

    public static void StopOurs()
    {
        if (_crafting)
        {
            _crafting = false;
            SetEnduranceStatus(false);
        }
    }

    public static bool IsBusy() => Busy();

    // Artisan pauses a running list itself on errors and IsBusy stays true while it waits for the player.
    public static bool IsListHalted() => IsListPaused() || (GetStopRequest() && Busy());

    public static bool IsCrafting() => IsBusy() && !IsListHalted();
}
