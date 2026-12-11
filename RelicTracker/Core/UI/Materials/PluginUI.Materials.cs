using RelicTracker.Resources;
using RelicTracker.Resources.Materials;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const ImGuiTableFlags ShoppingTableFlags =
        ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.BordersOuterH | ImGuiTableFlags.RowBg;

    private string materialFilter = string.Empty;
    private string? cachedShoppingExpansionId;
    private string? cachedShoppingLineFilter;
    private int cachedShoppingGeneration;
    private long cachedShoppingOwnedStamp;
    private List<ShoppingMaterialRow>? cachedShoppingMaterials;

    private void DrawTrackerTab()
    {
        trackerTabVisible = true;
        RefreshCollectIfStale();
        if (config.TrackerLineFilter.Length > 0
            && !catalog.LinesFor(config.SelectedExpansionId).Any(line => line.CollectType == config.TrackerLineFilter)
            && !catalog.ArmorLinesFor(config.SelectedExpansionId).Any(armor => armor.LineName == config.TrackerLineFilter))
        {
            config.TrackerLineFilter = string.Empty;
        }

        var listWidth = Math.Min(ImGui.GetFontSize() * 17f, ImGui.GetContentRegionAvail().X * 0.38f);
        using (var list = ImRaii.Child("##material_scopes", new(listWidth, -1), true))
        {
            if (list)
            {
                DrawMaterialScopes();
            }
        }

        ImGui.SameLine();
        using var detail = ImRaii.Child("##material_detail", new(0, -1), false);
        if (!detail)
        {
            return;
        }

        ImGui.TextColored(HeaderColor, config.TrackerLineFilter.Length == 0
            ? Loc.Format(MaterialsStrings.AllOfExpansion, GameText.Expansion(config.SelectedExpansionId))
            : GameText.Name(config.TrackerLineFilter));
        float controlWidth = Math.Min(208, (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) / 2);
        ImGui.SetNextItemWidth(controlWidth);
        ImGui.InputTextWithHint("##MaterialSearch", MaterialsStrings.FindAMaterial, ref materialFilter, 128);
        ImGui.SameLine();
        bool showOwned = !config.HideCompleteMaterials;
        if (ImGui.Checkbox(MaterialsStrings.IncludeReadyItems + "##include_ready_items", ref showOwned))
        {
            config.HideCompleteMaterials = !showOwned;
            config.OnSettingChanged();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(MaterialsStrings.AlsoShowMaterialsYouAlreadyHaveEnoughOf);
        }

        EndStickyHeader();

        DrawMaterialsPlan(config.SelectedExpansionId);
    }

    // Same list as the Relics and Armor tabs: an expansion as a whole, or one line in it.
    private void DrawMaterialScopes()
    {
        foreach (var expansion in data.Manifest.Expansions)
        {
            string[] scopes = [.. catalog.LinesFor(expansion).Select(line => line.CollectType),
                .. catalog.ArmorLinesFor(expansion).Select(armor => armor.LineName)];
            if (scopes.Length == 0)
            {
                continue;
            }

            using var id = ImRaii.PushId(expansion);
            ImGui.Spacing();
            ImGui.TextColored(HeaderColor, GameText.Expansion(expansion));
            var isExpansion = config.SelectedExpansionId == expansion;
            // With one line, "all relics" is that line.
            if (scopes.Length > 1
                && ImGui.Selectable(MaterialsStrings.AllRelicsInExpansion + "##all", isExpansion && config.TrackerLineFilter.Length == 0))
            {
                config.SelectedExpansionId = expansion;
                config.TrackerLineFilter = string.Empty;
                config.OnSettingChanged();
            }

            foreach (var scope in scopes)
            {
                var selected = isExpansion && (config.TrackerLineFilter == scope || (scopes.Length == 1 && config.TrackerLineFilter.Length == 0));
                if (ImGui.Selectable(GameText.Name(scope) + "##" + scope, selected))
                {
                    config.SelectedExpansionId = expansion;
                    config.TrackerLineFilter = scope;
                    config.OnSettingChanged();
                }
            }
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
        cachedShoppingMaterials = null;
        cachedShoppingExpansionId = null;
        cachedShoppingLineFilter = null;
        cachedShoppingGeneration = 0;
        cachedShoppingOwnedStamp = 0;
    }

    private List<ShoppingMaterialRow> GetTrackerShoppingMaterials(
        string expansionId,
        string? lineFilter,
        Func<uint, uint> ownedLookup)
    {
        long ownedStamp = OwnedCountRefreshStamp();
        if (cachedShoppingMaterials is not null
            && cachedShoppingExpansionId == expansionId
            && cachedShoppingLineFilter == lineFilter
            && cachedShoppingGeneration == cacheGeneration
            && cachedShoppingOwnedStamp == ownedStamp)
        {
            return cachedShoppingMaterials;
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

        cachedShoppingMaterials = materials;
        cachedShoppingExpansionId = expansionId;
        cachedShoppingLineFilter = lineFilter;
        cachedShoppingGeneration = cacheGeneration;
        cachedShoppingOwnedStamp = ownedStamp;
        return materials;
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
