using ECommons.EzIpcManager;

namespace RelicTracker.IPC;

internal readonly record struct StoredItem(uint ItemId, bool Hq, uint Quantity, ulong RetainerId, string ContainerType, string RetainerName = "");

internal static class MogVaultIpc
{
    private const string InternalName = "MogVault";
    private const int RequiredContractVersion = 1;

    [EzIPC] private static Func<int> Version { get; set; } = null!;
    [EzIPC("IsReady")] private static Func<bool> VaultReady { get; set; } = null!;
    [EzIPC] private static Func<uint, bool, long> GetItemCount { get; set; } = null!;
    [EzIPC] private static Func<string, string?> Query { get; set; } = null!;

    static MogVaultIpc() => EzIPC.Init(typeof(MogVaultIpc), InternalName, SafeWrapper.AnyException);

    public static bool IsInstalled => IpcGate.IsInstalled(InternalName);

    public static bool IsEnabled => IpcGate.IsLoaded(InternalName);

    public static bool IsReady => Version() == RequiredContractVersion && VaultReady();

    public static uint GetOwnedCount(uint itemId) => (uint)Math.Clamp(GetItemCount(itemId, true), 0, uint.MaxValue);

    public static IReadOnlyList<StoredItem> Locations(ulong characterId, IReadOnlyCollection<uint> itemIds)
    {
        if (!IsReady || characterId == 0 || itemIds.Count == 0)
        {
            return [];
        }

        try
        {
            using var response = JsonDocument.Parse(Query(JsonSerializer.Serialize(new { itemIds, characterId, maxResults = 5000 })) ?? "{}");
            return [.. response.RootElement.GetProperty("locations").EnumerateArray().Select(entry => new StoredItem(
                entry.GetProperty("itemId").GetUInt32(),
                entry.GetProperty("hq").GetBoolean(),
                (uint)Math.Clamp(entry.GetProperty("quantity").GetInt64(), 0, uint.MaxValue),
                entry.GetProperty("retainerId").GetUInt64(),
                entry.GetProperty("containerType").GetString() ?? string.Empty,
                entry.TryGetProperty("retainerName", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString()! : string.Empty))];
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] MogVault.Query failed.");
            return [];
        }
    }
}
