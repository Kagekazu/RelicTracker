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

    private RelicLineStatus StatusOf(RelicLine line) => GetStatuses().First(status => status.Line == line);

    public void OnLanguageChanged() => InvalidateShoppingCache();

    private void InvalidateShoppingCache()
    {
        cachedShoppingMaterials.Clear();
        cachedArmorShort.Clear();
        cachedLineShort.Clear();
        cachedShoppingGeneration = 0;
        cachedShoppingOwnedStamp = 0;
    }

    private List<ShoppingMaterialRow> MaterialsFor(RelicLine line, Func<uint, uint> ownedLookup)
    {
        RefreshShoppingCache();
        if (!cachedShoppingMaterials.TryGetValue(line.CollectType, out var materials))
        {
            cachedShoppingMaterials[line.CollectType] = materials = data.Expansions.TryGetValue(line.Expansion, out var sheet)
                ? MergeByMaterial(ShoppingListBuilder.Build(sheet, StatusOf(line), GetOwnership(), ownedLookup, data.MaterialSources, data.MaterialIdsByName,
                    config.LucisFirstJob, IsQuestDone, UsedToward))
                : [];
        }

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

    private static string? PurchaseSummary(ShoppingMaterialRow row) =>
        row.Purchase is not { Unit: > 0 } purchase ? null
        : row.Short > 0 ? Loc.Format(MaterialsStrings.CostEachForRest, purchase.Unit, GameText.Name(purchase.Currency), purchase.Unit * row.Short)
        : Loc.Format(MaterialsStrings.CostEach, purchase.Unit, GameText.Name(purchase.Currency));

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

    private static string JobCount(int count) => Loc.Format(count == 1 ? MaterialsStrings.OneJob : MaterialsStrings.CountJobs, count);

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
