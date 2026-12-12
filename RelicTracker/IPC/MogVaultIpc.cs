using System.Text.Json;
using Dalamud.Plugin.Ipc;
using ECommons.Reflection;

namespace RelicTracker.IPC;

internal readonly record struct StoredItem(uint ItemId, bool Hq, uint Quantity, ulong RetainerId, string ContainerType);

internal static class MogVaultIpc
{
    private const string InternalName = "MogVault";
    private const int RequiredContractVersion = 1;

    private static ICallGateSubscriber<int>? _version;
    private static ICallGateSubscriber<bool>? _isReady;
    private static ICallGateSubscriber<object>? _ready;
    private static ICallGateSubscriber<uint, bool, long>? _getItemCount;
    private static ICallGateSubscriber<string, string>? _query;
    private static bool _ipcBound;

    public static bool IsInstalled =>
        Svc.PluginInterface.InstalledPlugins.Any(plugin => plugin.InternalName == InternalName);

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    public static bool IsBound => _ipcBound && _getItemCount != null;

    private static (long Tick, bool Ready) _readyCache = (0, false);

    // Cached for a second: it scans the plugin list by reflection.
    public static bool IsReady
    {
        get
        {
            long now = Environment.TickCount64;
            if (_readyCache.Tick == 0 || now - _readyCache.Tick >= 1_000)
            {
                _readyCache = (now, IsBound && IsEnabled && HasRequiredContract() && InvokeIsReady());
            }

            return _readyCache.Ready;
        }
    }

    public static void Init()
    {
        _version = Svc.PluginInterface.GetIpcSubscriber<int>("MogVault.Version");
        _isReady = Svc.PluginInterface.GetIpcSubscriber<bool>("MogVault.IsReady");
        _ready = Svc.PluginInterface.GetIpcSubscriber<object>("MogVault.Ready");
        _ready.Subscribe(OnMogVaultReady);
        OnMogVaultReady();
    }

    public static void Dispose()
    {
        _ready?.Unsubscribe(OnMogVaultReady);
        _version = null;
        _isReady = null;
        _ready = null;
        _getItemCount = null;
        _query = null;
        _ipcBound = false;
        _readyCache = (0, false);
    }

    // Callers check IsReady once per lookup batch; it is too slow to repeat for every item.
    public static uint GetOwnedCount(uint itemId)
    {
        if (_getItemCount == null)
        {
            return 0;
        }

        try
        {
            long count = _getItemCount.InvokeFunc(itemId, true);
            return count <= 0 ? 0 : (uint)Math.Min(count, uint.MaxValue);
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[RelicTracker] MogVault IPC query failed for item {ItemId}.", itemId);
            return 0;
        }
    }

    public static IReadOnlyList<StoredItem> Locations(ulong characterId, IReadOnlyCollection<uint> itemIds)
    {
        if (_query == null || !IsReady || characterId == 0 || itemIds.Count == 0)
        {
            return [];
        }

        try
        {
            using var response = JsonDocument.Parse(_query.InvokeFunc(JsonSerializer.Serialize(new { itemIds, characterId, maxResults = 5000 })));
            return [.. response.RootElement.GetProperty("locations").EnumerateArray().Select(entry => new StoredItem(
                entry.GetProperty("itemId").GetUInt32(),
                entry.GetProperty("hq").GetBoolean(),
                (uint)Math.Clamp(entry.GetProperty("quantity").GetInt64(), 0, uint.MaxValue),
                entry.GetProperty("retainerId").GetUInt64(),
                entry.GetProperty("containerType").GetString() ?? string.Empty))];
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] MogVault.Query failed.");
            return [];
        }
    }

    private static void OnMogVaultReady()
    {
        if (_ipcBound || !HasRequiredContract() || !InvokeIsReady())
        {
            return;
        }

        try
        {
            _getItemCount = Svc.PluginInterface.GetIpcSubscriber<uint, bool, long>("MogVault.GetItemCount");
            _query = Svc.PluginInterface.GetIpcSubscriber<string, string>("MogVault.Query");
            _ipcBound = true;
            Svc.Log.Information("[RelicTracker] MogVault IPC ready.");
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[RelicTracker] Failed to bind MogVault IPC.");
        }
    }

    private static bool HasRequiredContract()
    {
        if (_version is not { HasFunction: true })
        {
            return false;
        }

        try
        {
            return _version.InvokeFunc() == RequiredContractVersion;
        }
        catch
        {
            return false;
        }
    }

    private static bool InvokeIsReady()
    {
        if (_isReady == null)
        {
            return false;
        }

        try
        {
            return _isReady.InvokeFunc();
        }
        catch
        {
            return false;
        }
    }
}
