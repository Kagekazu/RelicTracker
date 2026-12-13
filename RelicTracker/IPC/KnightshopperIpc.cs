using System.Text.Json;
using ECommons.EzIpcManager;
using ECommons.Reflection;
using RelicTracker.Resources;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

// Values must match Knightshopper's IPC v2 currency IDs.
internal enum KnightshopperCurrency
{
    BicolorGemstone = 0,
    CompanySeal = 1,
    Gil = 2,
    Hunt = 3,
    MGP = 4,
    PVP = 5,
    Scrip = 6,
    Tomestone = 7,
    Firmament = 8,
    Cosmocredits = 9,
    OccultCrescent = 10,
}

internal enum KnightshopperStartResult
{
    Started = 0,
    Busy = 1,
    InvalidCurrency = 2,
    EmptyList = 3,
    NotReady = 4,
    NotLoggedIn = 5,
    NotAllowed = 6,
    ItemUnavailable = 7,
    InvalidQuantity = 8,
}

internal enum KnightshopperPurchaseState
{
    Unknown = 0,
    Running = 1,
    CancellationRequested = 2,
    Succeeded = 3,
    Failed = 4,
    Cancelled = 5,
}

internal readonly record struct KnightshopperStatus(
    KnightshopperPurchaseState State,
    int CurrentIndex,
    int TotalItems,
    uint CurrentItemId,
    string Message)
{
    public bool IsFinished =>
        State is KnightshopperPurchaseState.Succeeded or KnightshopperPurchaseState.Failed or KnightshopperPurchaseState.Cancelled;
}

internal static class KnightshopperIpc
{
    private const string InternalName = "Knightshopper";
    private const int RequiredApiVersion = 4;

    [EzIPC] private static Func<int> ApiVersion { get; set; } = null!;
    [EzIPC("IsBusy")] private static Func<bool> Busy { get; set; } = null!;
    [EzIPC("Purchase.StartItems")] private static Func<int, (uint ItemId, uint Quantity)[], (int Result, Guid Operation, string Message)> StartItems { get; set; } = null!;
    [EzIPC("Purchase.GetStatus", wrapper: SafeWrapper.None)] private static Func<Guid, (int State, int Index, int Total, uint ItemId, string Message)> PurchaseStatus { get; set; } = null!;
    [EzIPC("Purchase.Cancel")] private static Func<Guid, bool> CancelPurchase { get; set; } = null!;
    [EzIPC("List.SyncShoppingList", wrapper: SafeWrapper.None)] private static Func<int, string, (uint ItemId, uint Quantity)[], (int Result, Guid ListId, string Message)> SyncShoppingList { get; set; } = null!;

    static KnightshopperIpc() => EzIPC.Init(typeof(KnightshopperIpc), InternalName, SafeWrapper.AnyException);

    public static Guid? ActiveOperation { get; private set; }

    public static KnightshopperCurrency? ActiveCurrency { get; private set; }

    public static bool IsInstalled =>
        IsEnabled || Svc.PluginInterface.InstalledPlugins.Any(plugin => plugin.InternalName == InternalName);

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    public static bool IsReady => ApiVersion() >= RequiredApiVersion;

    public static bool IsBusy() => IsReady && Busy();

    // With this setting on, retainers and other storage count toward the totals it buys up to. Its IPC doesn't say which is on.
    public static bool CountsStorage()
    {
        try
        {
            var settings = Path.Combine(Svc.PluginInterface.ConfigFile.DirectoryName ?? string.Empty, $"{InternalName}.json");
            return File.Exists(settings) && CountsStorage(File.ReadAllText(settings));
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Could not read Knightshopper's storage setting.");
            return false;
        }
    }

    public static bool CountsStorage(string settings)
    {
        using var json = JsonDocument.Parse(settings);
        return json.RootElement.TryGetProperty("UseMogVaultForTotalAmounts", out var value) && value.ValueKind == JsonValueKind.True;
    }

    // Quantities are target inventory totals, not amounts to buy.
    public static bool TryStartItems(
        KnightshopperCurrency currency,
        (uint ItemId, uint Quantity)[] items,
        out Guid operation,
        out string message)
    {
        operation = Guid.Empty;
        if (!IsReady)
        {
            message = IntegrationsStrings.EnableOrUpdateKnightshopperInXlpluginsToBuyMaterials;
            return false;
        }

        var response = StartItems((int)currency, items);
        if ((KnightshopperStartResult)response.Result is not KnightshopperStartResult.Started and var refused)
        {
            message = DescribeStartFailure(refused, response.Message);
            return false;
        }

        // A call that failed answers result 0 (started) with an empty operation ID.
        if (response.Operation == Guid.Empty)
        {
            message = IntegrationsStrings.KnightshopperDidntStartBuyingTryAgain;
            return false;
        }

        operation = response.Operation;
        ActiveOperation = operation;
        ActiveCurrency = currency;
        message = response.Message;
        return true;
    }

    public static KnightshopperStatus? GetActiveStatus() => ActiveOperation is { } operationId ? GetStatus(operationId) : null;

    public static KnightshopperStatus? GetStatus(Guid operationId)
    {
        if (!IsReady)
        {
            return null;
        }

        // An empty answer would read as an unknown purchase, so a failed poll says so instead.
        try
        {
            var status = PurchaseStatus(operationId);
            return new((KnightshopperPurchaseState)status.State, status.Index, status.Total, status.ItemId, status.Message);
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] Knightshopper.Purchase.GetStatus failed.");
            return null;
        }
    }

    public static bool CancelActive() => ActiveOperation is { } operationId && Cancel(operationId);

    public static bool Cancel(Guid operationId) => CancelPurchase(operationId);

    public static void ClearActive()
    {
        ActiveOperation = null;
        ActiveCurrency = null;
    }

    public static bool TryParseCurrency(string? obtainVia, out KnightshopperCurrency currency)
    {
        KnightshopperCurrency? parsed = obtainVia switch
        {
            "Gil" => KnightshopperCurrency.Gil,
            "Tomestones" => KnightshopperCurrency.Tomestone,
            "Scrips" => KnightshopperCurrency.Scrip,
            "GC seals" => KnightshopperCurrency.CompanySeal,
            "Bicolor Gemstones" => KnightshopperCurrency.BicolorGemstone,
            "Skybuilders' Scrips" => KnightshopperCurrency.Firmament,
            "Hunt seals" => KnightshopperCurrency.Hunt,
            "Cosmocredits" => KnightshopperCurrency.Cosmocredits,
            "MGP" => KnightshopperCurrency.MGP,
            "PvP" => KnightshopperCurrency.PVP,
            _ => null,
        };

        currency = parsed ?? default;
        return parsed.HasValue;
    }

    public static string CurrencyLabel(KnightshopperCurrency currency) => currency switch
    {
        KnightshopperCurrency.BicolorGemstone => IntegrationsStrings.BicolorGemstones,
        KnightshopperCurrency.CompanySeal => IntegrationsStrings.GrandCompanySeals,
        KnightshopperCurrency.Hunt => IntegrationsStrings.HuntSeals,
        KnightshopperCurrency.PVP => IntegrationsStrings.PvpCurrency,
        KnightshopperCurrency.Scrip => IntegrationsStrings.Scrips,
        KnightshopperCurrency.Tomestone => IntegrationsStrings.Tomestones,
        KnightshopperCurrency.Firmament => IntegrationsStrings.SkybuildersScrips,
        KnightshopperCurrency.OccultCrescent => IntegrationsStrings.OccultCrescent,
        _ => currency.ToString(),
    };

    public static (bool Saved, string Message) SyncList(
        KnightshopperCurrency currency, string name, (uint ItemId, uint Quantity)[] items)
    {
        if (!IsReady)
        {
            return (false, IntegrationsStrings.EnableOrUpdateKnightshopperInXlpluginsToSaveShoppingLists);
        }

        // An empty answer would read as result 0 (saved).
        try
        {
            var (result, _, message) = SyncShoppingList((int)currency, name, items);
            return (KnightshopperStartResult)result switch
            {
                KnightshopperStartResult.Started => (true, Loc.Format(IntegrationsStrings.ShoppingListSavedOpenKnightshopperAndSelectXUnderY, name, CurrencyLabel(currency))),
                KnightshopperStartResult.NotAllowed => (false, IntegrationsStrings.InKnightshopperSettingsOpenIpcTurnOnBothPurchaseOptionsAndAddRelicTracker),
                _ => (false, string.IsNullOrWhiteSpace(message) ? IntegrationsStrings.KnightshopperCouldNotSaveTheListTryAgain : message),
            };
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Knightshopper.List.SyncShoppingList failed.");
            return (false, IntegrationsStrings.KnightshopperCouldNotSaveTheListTryAgain);
        }
    }

    private static string DescribeStartFailure(KnightshopperStartResult result, string text)
    {
        var reason = result switch
        {
            KnightshopperStartResult.Busy => IntegrationsStrings.KnightshopperIsAlreadyBusy,
            KnightshopperStartResult.NotAllowed =>
                IntegrationsStrings.InKnightshopperSettingsOpenIpcTurnOnBothPurchaseOptionsAndAddRelicTracker,
            KnightshopperStartResult.ItemUnavailable => IntegrationsStrings.KnightshopperCantBuyOneOfTheseItemsWithThisCurrency,
            KnightshopperStartResult.NotLoggedIn => IntegrationsStrings.NotLoggedIn,
            KnightshopperStartResult.EmptyList => IntegrationsStrings.NothingToBuy,
            KnightshopperStartResult.NotReady => IntegrationsStrings.KnightshopperIsntReadyYetTryAgainInAMoment,
            _ => IntegrationsStrings.KnightshopperDidNotStartTryAgain,
        };

        return string.IsNullOrWhiteSpace(text) ? reason : Loc.Format(IntegrationsStrings.ReasonAndText, reason, text);
    }
}
