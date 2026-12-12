using Dalamud.Plugin.Ipc;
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
    private static readonly Version MinimumPluginVersion = new(1, 0, 2, 0);
    private const int RequiredApiVersion = 4;
    private const long BindRetryMs = 5_000;

    private static ICallGateSubscriber<int>? _apiVersion;
    private static ICallGateSubscriber<bool>? _isBusy;
    private static ICallGateSubscriber<int, (uint ItemId, uint Quantity)[], (int, Guid, string)>? _startItems;
    private static ICallGateSubscriber<Guid, (int, int, int, uint, string)>? _getStatus;
    private static ICallGateSubscriber<Guid, bool>? _cancel;
    private static ICallGateSubscriber<int, string, (uint ItemId, uint Quantity)[], (int Result, Guid ListId, string Message)>? _syncList;
    private static bool _ipcBound;
    private static bool _loggedBindFailure;
    private static long _lastBindAttemptTick;

    public static Guid? ActiveOperation { get; private set; }

    public static KnightshopperCurrency? ActiveCurrency { get; private set; }

    public static bool IsInstalled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true)
        || Svc.PluginInterface.InstalledPlugins.Any(plugin => plugin.InternalName == InternalName);

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    public static bool IsReady
    {
        get
        {
            EnsureBound();
            return _ipcBound && HasRequiredApi();
        }
    }

    public static void Init() => EnsureBound();

    public static void Dispose()
    {
        _apiVersion = null;
        _isBusy = null;
        _startItems = null;
        _getStatus = null;
        _cancel = null;
        _syncList = null;
        _ipcBound = false;
        _loggedBindFailure = false;
        _lastBindAttemptTick = 0;
        ActiveOperation = null;
        ActiveCurrency = null;
    }

    public static bool IsBusy()
    {
        if (!IsReady || _isBusy == null)
        {
            return false;
        }

        try
        {
            return _isBusy.InvokeFunc();
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[RelicTracker] Knightshopper.IsBusy failed.");
            return false;
        }
    }

    // Quantities are target inventory totals, not amounts to buy.
    public static bool TryStartItems(
        KnightshopperCurrency currency,
        (uint ItemId, uint Quantity)[] items,
        out Guid operation,
        out string message)
    {
        operation = Guid.Empty;
        if (!IsReady || _startItems == null)
        {
            message = IntegrationsStrings.EnableOrUpdateKnightshopperInXlpluginsToBuyMaterials;
            return false;
        }

        try
        {
            (int result, Guid operationId, string text) = _startItems.InvokeFunc((int)currency, items);
            var startResult = (KnightshopperStartResult)result;
            if (startResult != KnightshopperStartResult.Started)
            {
                message = DescribeStartFailure(startResult, text);
                return false;
            }

            operation = operationId;
            ActiveOperation = operationId;
            ActiveCurrency = currency;
            message = text;
            return true;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[RelicTracker] Knightshopper.Purchase.StartItems failed.");
            message = IntegrationsStrings.KnightshopperDidntStartBuyingTryAgain;
            return false;
        }
    }

    public static KnightshopperStatus? GetActiveStatus() => ActiveOperation is { } operationId ? GetStatus(operationId) : null;

    public static KnightshopperStatus? GetStatus(Guid operationId)
    {
        if (!IsReady || _getStatus == null)
        {
            return null;
        }

        try
        {
            (int state, int index, int total, uint itemId, string text) = _getStatus.InvokeFunc(operationId);
            return new((KnightshopperPurchaseState)state, index, total, itemId, text);
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[RelicTracker] Knightshopper.Purchase.GetStatus failed.");
            return null;
        }
    }

    public static bool CancelActive() => ActiveOperation is { } operationId && Cancel(operationId);

    public static bool Cancel(Guid operationId)
    {
        if (!IsReady || _cancel == null)
        {
            return false;
        }

        try
        {
            return _cancel.InvokeFunc(operationId);
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[RelicTracker] Knightshopper.Purchase.Cancel failed.");
            return false;
        }
    }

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
        try
        {
            if (!IsReady)
            {
                return (false, IntegrationsStrings.EnableOrUpdateKnightshopperInXlpluginsToSaveShoppingLists);
            }

            _syncList ??= Svc.PluginInterface.GetIpcSubscriber<int, string, (uint ItemId, uint Quantity)[], (int Result, Guid ListId, string Message)>(
                "Knightshopper.List.SyncShoppingList");
            if (!_syncList.HasFunction)
            {
                return (false, IntegrationsStrings.KnightshopperCouldNotSaveYourListReloadOrUpdateInXlplugins);
            }

            var response = _syncList.InvokeFunc((int)currency, name, items);
            if (response.Result == (int)KnightshopperStartResult.Started)
            {
                return (true, Loc.Format(IntegrationsStrings.ShoppingListSavedOpenKnightshopperAndSelectXUnderY, name, CurrencyLabel(currency)));
            }

            if (response.Result == (int)KnightshopperStartResult.NotAllowed)
            {
                return (false, IntegrationsStrings.InKnightshopperSettingsOpenIpcTurnOnBothPurchaseOptionsAndAddRelicTracker);
            }

            return (false, string.IsNullOrWhiteSpace(response.Message)
                ? IntegrationsStrings.KnightshopperCouldNotSaveTheListTryAgain
                : response.Message);
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[RelicTracker] Knightshopper.List.SyncShoppingList failed.");
            return (false, IntegrationsStrings.KnightshopperCouldNotSaveTheListTryAgainAfterReopening);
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

    private static bool HasRequiredApi()
    {
        try
        {
            return _apiVersion is { HasFunction: true } && _apiVersion.InvokeFunc() >= RequiredApiVersion;
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[RelicTracker] Knightshopper.ApiVersion failed.");
            return false;
        }
    }

    private static void EnsureBound()
    {
        if (_ipcBound)
        {
            if (_apiVersion?.HasFunction == true)
            {
                return;
            }

            // Knightshopper was disabled or unloaded. Drop the subscribers too: a reload can bring new gates.
            Dispose();
            Svc.Log.Information("[RelicTracker] Knightshopper IPC gone.");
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
            _apiVersion ??= Svc.PluginInterface.GetIpcSubscriber<int>("Knightshopper.ApiVersion");
            _isBusy ??= Svc.PluginInterface.GetIpcSubscriber<bool>("Knightshopper.IsBusy");
            _startItems ??= Svc.PluginInterface.GetIpcSubscriber<int, (uint ItemId, uint Quantity)[], (int, Guid, string)>(
                "Knightshopper.Purchase.StartItems");
            _getStatus ??= Svc.PluginInterface.GetIpcSubscriber<Guid, (int, int, int, uint, string)>("Knightshopper.Purchase.GetStatus");
            _cancel ??= Svc.PluginInterface.GetIpcSubscriber<Guid, bool>("Knightshopper.Purchase.Cancel");

            if (!HasRequiredApi())
            {
                return;
            }

            _ipcBound = true;
            _loggedBindFailure = false;
            Svc.Log.Information("[RelicTracker] Knightshopper IPC ready.");
        }
        catch (Exception ex)
        {
            if (!_loggedBindFailure)
            {
                Svc.Log.Debug(ex, "[RelicTracker] Knightshopper IPC not available yet.");
                _loggedBindFailure = true;
            }
        }
    }
}
