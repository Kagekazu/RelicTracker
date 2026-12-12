using RelicTracker.Resources;
using RelicTracker.Resources.Materials;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const ImGuiTableFlags ShoppingTableFlags =
        ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.BordersOuterH | ImGuiTableFlags.RowBg;

    private string materialFilter = string.Empty;
    private readonly Dictionary<string, List<ShoppingMaterialRow>> cachedShoppingMaterials = [];
    private readonly Dictionary<string, int> cachedArmorShort = [];
    private readonly Dictionary<string, int> cachedLineShort = [];
    private int cachedShoppingGeneration;
    private long cachedShoppingOwnedStamp;

    private void DrawTrackerTab()
    {
        trackerTabVisible = true;
        RefreshCollectIfStale();
        var selection = MaterialsSelection();
        var listWidth = Math.Min(ImGui.GetFontSize() * 17f, ImGui.GetContentRegionAvail().X * 0.38f);
        using (var list = ImRaii.Child("##material_scopes", new(listWidth, -1), true))
        {
            if (list)
            {
                DrawMaterialsList(selection);
            }
        }

        ImGui.SameLine();
        using var detail = ImRaii.Child("##material_detail", new(0, -1), false);
        if (detail)
        {
            DrawMaterialsPage(selection);
        }
    }

    private IReadOnlyList<RelicLineStatus> TrackerStatuses(string expansionId, string? lineFilter) =>
    [
        .. GetStatuses()
            .Where(status => string.Equals(status.Line.Expansion, expansionId, StringComparison.Ordinal))
            .Where(status => string.IsNullOrEmpty(lineFilter)
                             || string.Equals(status.Line.CollectType, lineFilter, StringComparison.Ordinal))
    ];

    public void OnLanguageChanged() => InvalidateShoppingCache();

    private void InvalidateShoppingCache()
    {
        cachedShoppingMaterials.Clear();
        cachedArmorShort.Clear();
        cachedLineShort.Clear();
        cachedShoppingGeneration = 0;
        cachedShoppingOwnedStamp = 0;
    }

    private List<ShoppingMaterialRow> GetTrackerShoppingMaterials(
        string expansionId,
        string? lineFilter,
        Func<uint, uint> ownedLookup)
    {
        RefreshShoppingCache();
        var key = $"{expansionId}|{lineFilter}";
        if (cachedShoppingMaterials.TryGetValue(key, out var cached))
        {
            return cached;
        }

        RelicOwnership ownership = GetOwnership();
        IReadOnlyList<RelicLineStatus> statuses = GetStatuses();
        List<ShoppingMaterialRow> materials = data.Expansions.TryGetValue(expansionId, out var sheet)
            ? ShoppingListBuilder.Build(
                expansionId,
                sheet,
                statuses,
                ownership,
                ownedLookup,
                data.MaterialSources,
                data.MaterialIdsByName,
                lineFilter,
                config.LucisFirstJob,
                IsQuestDone)
            : [];

        cachedShoppingMaterials[key] = materials;
        return materials;
    }

    private void RefreshShoppingCache()
    {
        long ownedStamp = OwnedCountRefreshStamp();
        if (cachedShoppingGeneration != cacheGeneration || cachedShoppingOwnedStamp != ownedStamp)
        {
            cachedShoppingMaterials.Clear();
            cachedArmorShort.Clear();
            cachedLineShort.Clear();
            cachedShoppingGeneration = cacheGeneration;
            cachedShoppingOwnedStamp = ownedStamp;
        }
    }

    private static string? PurchaseSummary(ShoppingMaterialRow row)
    {
        if (row.Purchase is not { Unit: > 0 } purchase)
        {
            return string.IsNullOrEmpty(row.ObtainLabel) ? null : row.ObtainLabel;
        }

        long unit = purchase.Unit;
        var currency = purchase.Currency;
        var summary = Loc.Format(MaterialsStrings.PurchaseSummary, unit, currency, row.Need, unit * row.Need, currency);
        if (row.Short > 0)
        {
            summary += Loc.Format(MaterialsStrings.PurchaseSummaryShortfall, row.Short, unit * row.Short, currency);
        }

        return summary;
    }

    private void DrawQuestRewardsSubsection(string configKey, IReadOnlyList<ShoppingQuestRewardRow> rewards)
    {
        var ownedCount = rewards.Count(row => row.Owned > 0);
        var badge = ownedCount > 0
            ? Loc.Format(MaterialsStrings.RewardsInInventory, ownedCount, rewards.Count)
            : Loc.Format(rewards.Count == 1 ? MaterialsStrings.OneReward : MaterialsStrings.CountRewards, rewards.Count);
        DrawQuestRewardsSection(
            configKey,
            rewards,
            Loc.Format(MaterialsStrings.PrefarmedQuestRewards, badge) + $"###{configKey}",
            MaterialsStrings.RewardsYouHaveCountTowardUpgrades,
            ShoppingTableFlags,
            ownedColumnWidth: 64,
            showResolvedTooltip: true);
    }

    private static string Plural(int count, string noun) => Loc.Format(
        (noun, count == 1) switch
        {
            ("job", true) => MaterialsStrings.OneJob,
            ("job", false) => MaterialsStrings.CountJobs,
            ("item", true) => MaterialsStrings.OneItem,
            ("item", false) => MaterialsStrings.CountItems,
            _ => count == 1 ? MaterialsStrings.OneReward : MaterialsStrings.CountRewards,
        }, count);

    private bool DrawCollapsingSection(string configKey, string header, bool defaultOpen)
    {
        var isOpen = config.ExpandedMaterialSections.TryGetValue(configKey, out var saved) ? saved : defaultOpen;
        var nodeOpen = ImGui.CollapsingHeader(header, isOpen ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None);
        if (nodeOpen != isOpen)
        {
            config.ExpandedMaterialSections[configKey] = nodeOpen;
            config.OnSettingChanged();
        }

        return nodeOpen;
    }
}
