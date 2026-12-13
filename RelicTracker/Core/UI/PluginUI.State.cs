using Dalamud.Game.Inventory.InventoryEventArgTypes;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using RelicTracker.IPC;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const long InventoryCacheBucketMs = 10_000;
    private const long TrackerInventoryRefreshMs = 2_000;
    private const long InventoryCountsDebounceMs = 1_000;
    private const long StepDoneScanMs = 1_000;

    private RelicOwnership? cachedOwnership;
    private ulong cachedLocalContentId;
    private ulong cachedOwnershipCharacterId;
    private long cachedOwnershipInventoryStamp;
    private DateTime? cachedOwnershipStamp;
    private Dictionary<uint, uint>? ownedCountCache;
    private long ownedCountCacheStamp;
    private int cacheGeneration;
    private bool inventoryCountsDirty;
    private long lastInventoryCountsInvalidateTick;
    private long lastStepDoneScan;

    // Fires constantly in Eureka and other loot-heavy zones. Don't wipe relic ownership here: that rebuild walks
    // every relic via MogVault and hitched frames. Ownership still rolls on the 10s stamp.
    public void OnInventoryChanged(IReadOnlyCollection<InventoryEventArgs> _) =>
        inventoryCountsDirty = true;

    private void FlushInventoryCountInvalidation()
    {
        if (!inventoryCountsDirty)
        {
            return;
        }

        long now = Environment.TickCount64;
        if (lastInventoryCountsInvalidateTick != 0
            && now - lastInventoryCountsInvalidateTick < InventoryCountsDebounceMs)
        {
            return;
        }

        inventoryCountsDirty = false;
        lastInventoryCountsInvalidateTick = now;
        InvalidateOwnedCountCache();
        InvalidateShoppingCache();
    }

    public void OnCharacterChanged()
    {
        config.MigrateLegacyProgressIfNeeded();
        collectInputInitialized = false;
        InvalidateOwnershipCache();
    }

    public void OnCharacterLoggedOut(int type, int code)
    {
        config.PersistIfDirty();
        StopStepRunner();
        collectInputInitialized = false;
        InvalidateOwnershipCache();
    }

    public void OpenTo(RelicItemTarget target)
    {
        inspectedTier = null;
        armorSelection = null;
        config.SelectedExpansionId = target.ExpansionId;
        config.DetailExpansionId = target.ExpansionId;
        if (!string.IsNullOrEmpty(target.CollectType))
        {
            config.DetailCollectType = target.CollectType;
        }

        if (!string.IsNullOrEmpty(target.Job))
        {
            config.DetailJob = target.Job;
        }
        else if (target.Tab == RelicTrackerDestinationTab.Relic && !string.IsNullOrEmpty(target.CollectType)
                 && catalog.LinesFor(target.ExpansionId).FirstOrDefault(line => line.CollectType == target.CollectType) is { } relic
                 && DefaultJobSlot(relic, GetOwnership()) is var slot and >= 0 && slot < relic.JobList.Count)
        {
            config.DetailJob = relic.JobList[slot];
        }

        pendingArmorFocus = target.ArmorSet is not null && target.ArmorPiece >= 0
            ? (target.ArmorSet, target.ArmorTier, target.ArmorPiece)
            : null;
        if (target.Tab == RelicTrackerDestinationTab.Tracker)
        {
            materialFilter = target.Search ?? string.Empty;
        }

        config.TrackerLineFilter = target.CollectType
            ?? catalog.LinesFor(target.ExpansionId).Select(line => line.CollectType).FirstOrDefault()
            ?? string.Empty;

        page = target.Tab switch
        {
            RelicTrackerDestinationTab.Relic => Page.Upgrade,
            RelicTrackerDestinationTab.Tracker => Page.Materials,
            _ => Page.Collection,
        };
        config.OnSettingChanged();
        IsOpen = true;
    }

    private IReadOnlyList<RelicLineStatus>? cachedStatuses;
    private RelicOwnership? cachedStatusesOwnership;
    private bool cachedStatusesHidePhyseos;

    private IReadOnlyList<RelicLineStatus> GetStatuses()
    {
        var ownership = GetOwnership();
        if (cachedStatuses is null
            || !ReferenceEquals(ownership, cachedStatusesOwnership)
            || cachedStatusesHidePhyseos != config.HidePhyseosRelics)
        {
            cachedStatuses = RelicStatusService.Build(ownership, catalog, config.HidePhyseosRelics);
            cachedStatusesOwnership = ownership;
            cachedStatusesHidePhyseos = config.HidePhyseosRelics;
        }

        return cachedStatuses;
    }

    private RelicOwnership GetOwnership()
    {
        ulong collectCharacterId = config.CollectCharacterId;
        ulong localContentId = CharacterScope.CurrentContentId;
        DateTime? stamp = ffxivCollect.LastRefreshUtc;
        long inventoryStamp = InventoryCacheStamp();
        if (cachedOwnership is null
            || cachedOwnershipStamp != stamp
            || cachedOwnershipCharacterId != collectCharacterId
            || cachedLocalContentId != localContentId
            || cachedOwnershipInventoryStamp != inventoryStamp)
        {
            FfxivCollectSnapshot snapshot = collectCharacterId != 0 && ffxivCollect.Snapshot.CharacterId == collectCharacterId
                ? ffxivCollect.Snapshot
                : FfxivCollectSnapshot.Empty;
            CharacterProgress progress = config.CurrentCharacterProgress();
            // Without MogVault this only sees what is on the character.
            Func<uint, uint> ownedLookup = CreateOwnedLookup();
            HashSet<string> inventoryDone = RelicStatusService.BuildStepDoneKeys(catalog, ownedLookup);
            HashSet<string> inventoryArmorDone = RelicStatusService.BuildArmorPieceDoneKeys(catalog, ownedLookup);
            // The armoire, retainers and Cosmic research load late; a stage seen done once stays done.
            inventoryDone.UnionWith(progress.InventoryStepDone);
            inventoryArmorDone.UnionWith(progress.InventoryArmorPieceDone);
            config.SaveInventorySnapshot(inventoryDone, inventoryArmorDone);

            if (localContentId != 0 && AchievementsLoaded())
            {
                int saved = progress.AchievementStepDone.Count;
                progress.AchievementStepDone.UnionWith(RelicStatusService.BuildAchievementStepKeys(catalog, IsAchievementComplete));
                if (progress.AchievementStepDone.Count != saved)
                {
                    config.OnSettingChanged();
                }
            }

            inventoryDone.UnionWith(progress.AchievementStepDone);
            cachedOwnership = new(
                snapshot,
                progress.RelicStepDone,
                progress.ArmorPieceDone,
                inventoryDone,
                inventoryArmorDone);
            cachedOwnershipStamp = stamp;
            cachedOwnershipCharacterId = collectCharacterId;
            cachedLocalContentId = localContentId;
            cachedOwnershipInventoryStamp = inventoryStamp;
        }

        return cachedOwnership;
    }

    private void InvalidateOwnershipCache()
    {
        cachedOwnership = null;
        cachedOwnershipStamp = null;
        cachedOwnershipCharacterId = 0;
        cachedLocalContentId = 0;
        cachedOwnershipInventoryStamp = 0;
        cacheGeneration++;
        InvalidateShoppingCache();
        InvalidateOwnedCountCache();
    }

    // Runs ask this every frame: the bags answer at once, the full ownership scan (which hitches frames) at most once a second.
    private bool StepDoneNow(RelicLine line, int slot, int tier)
    {
        if (GetOnCharacterItemCount(line.RelicId(slot, tier)) > 0)
        {
            return true;
        }

        var now = Environment.TickCount64;
        if (now - lastStepDoneScan >= StepDoneScanMs)
        {
            lastStepDoneScan = now;
            InvalidateOwnershipCache();
        }

        return GetOwnership().IsStepDoneOrManual(line, slot, tier);
    }

    private static long InventoryCacheStamp() => Environment.TickCount64 / InventoryCacheBucketMs;

    private static unsafe bool AchievementsLoaded()
    {
        Achievement* achievements = Achievement.Instance();
        if (achievements->State == Achievement.AchievementState.Invalid)
        {
            achievements->RequestCompletedAchievements();
        }

        return achievements->IsLoaded();
    }

    private static unsafe bool IsAchievementComplete(uint id) => Achievement.Instance()->IsComplete((int)id);

    private long OwnedCountRefreshStamp()
    {
        long interval = trackerTabVisible ? TrackerInventoryRefreshMs : InventoryCacheBucketMs;
        return Environment.TickCount64 / interval;
    }

    private Func<uint, uint> CreateOwnedLookup()
    {
        long stamp = OwnedCountRefreshStamp();
        if (ownedCountCache is null || ownedCountCacheStamp != stamp)
        {
            ownedCountCache = new Dictionary<uint, uint>();
            ownedCountCacheStamp = stamp;
        }

        Dictionary<uint, uint> cache = ownedCountCache;
        bool mogVaultReady = MogVaultIpc.IsReady;
        return itemId =>
        {
            if (!cache.TryGetValue(itemId, out uint count))
            {
                var hqOnly = itemId is >= ShoppingListBuilder.HqItemOffset and < 2 * ShoppingListBuilder.HqItemOffset;
                count = hqOnly ? GetOnCharacterHqCount(itemId - ShoppingListBuilder.HqItemOffset) : GetOnCharacterItemCount(itemId);
                uint mogVault = mogVaultReady ? MogVaultIpc.GetOwnedCount(itemId) : 0;
                if (mogVault > count)
                {
                    count = mogVault;
                }

                cache[itemId] = count;
            }

            return count;
        };
    }

    private void InvalidateOwnedCountCache()
    {
        InvalidateStagePlan();
        ownedCountCache = null;
        ownedCountCacheStamp = 0;
    }

    private const uint CollectableItemOffset = 500_000;

    private static unsafe uint GetOnCharacterHqCount(uint itemId)
    {
        var inventory = InventoryManager.Instance();
        return inventory == null ? 0 : (uint)Math.Max(0, inventory->GetInventoryItemCount(itemId, isHq: true));
    }

    private static unsafe uint GetOnCharacterItemCount(uint itemId)
    {
        if (itemId == 0)
        {
            return 0;
        }

        InventoryManager* inventory = InventoryManager.Instance();
        if (inventory == null)
        {
            return 0;
        }

        int nq = inventory->GetInventoryItemCount(itemId);
        int hq = inventory->GetInventoryItemCount(itemId, isHq: true);
        return (uint)Math.Max(0, nq) + (uint)Math.Max(0, hq) + CollectableCount(itemId, 1);
    }

    // Without a minimum collectability the game's count skips collectables; they are counted under item + 500000
    // (GetItemCountInContainer 0x140877040, CollectablesShop held count 0x140F435E0).
    private static unsafe uint CollectableCount(uint itemId, int minCollectability)
    {
        var inventory = InventoryManager.Instance();
        return inventory == null || itemId == 0
            ? 0
            : (uint)Math.Max(0, inventory->GetInventoryItemCount(itemId + CollectableItemOffset, false, false, true, (short)minCollectability));
    }
}
