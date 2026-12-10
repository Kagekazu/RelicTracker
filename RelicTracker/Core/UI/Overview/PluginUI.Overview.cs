using Dalamud.Interface.Textures;
using Lumina.Excel.Sheets;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Overview;
using System.Numerics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private string collectionSearch = string.Empty;
    private bool restoreCollectionScroll;

    private void DrawRelicsTab(bool armorTab)
    {
        if (DrawCatalogLoadError())
        {
            return;
        }

        var listWidth = Math.Min(ImGui.GetFontSize() * 17f, ImGui.GetContentRegionAvail().X * 0.38f);
        using (var list = ImRaii.Child("##relic_list", new(listWidth, -1), true))
        {
            if (list)
            {
                DrawCollection(armorTab);
            }
        }

        ImGui.SameLine();
        using var detail = ImRaii.Child("##relic_detail", new(0, -1), false);
        if (detail)
        {
            DrawRelicTab(armorTab);
        }
    }

    private void DrawCollection(bool armorTab)
    {

        RefreshCollectIfStale();
        var ownership = GetOwnership();
        var statuses = GetStatuses();
        string query = collectionSearch.Trim();

        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##CollectionSearch", OverviewStrings.SearchRelicsExpansionsOrJobs, ref collectionSearch, 128))
        {
            query = collectionSearch.Trim();
            restoreCollectionScroll = true;
        }

        if (!MogVaultIpc.IsReady)
        {
            ImGui.TextWrapped(OverviewStrings.MogVaultIsOffShowingSavedProgress);
        }

        using var scroll = ImRaii.Child(armorTab ? "##ArmorScroll" : "##CollectionScroll", new(0, -1), false);
        if (!scroll)
        {
            return;
        }

        if (restoreCollectionScroll)
        {
            ImGui.SetScrollY(0);
            restoreCollectionScroll = false;
        }

        bool anyMatch = false;
        foreach (var expansion in catalog.Expansions)
        {
            var title = GameText.Expansion(expansion);
            bool wholeExpansion = Matches(title, query) || Matches(ExpansionNames.LongName(expansion), query) || Matches(expansion, query);
            var lines = statuses.Where(status => !armorTab && status.Line.Expansion == expansion
                && (wholeExpansion || Matches(status.Line.CollectType, query)
                    || status.Line.JobList.Any(job => Matches(job, query)))).ToArray();
            var armors = catalog.ArmorLinesFor(expansion).Where(armor => armorTab && (wholeExpansion
                || Matches(armor.LineName, query) || armor.Sets.Any(set => Matches(set.Name, query)))).ToArray();

            if (lines.Length == 0 && armors.Length == 0)
            {
                continue;
            }

            anyMatch = true;
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextColored(HeaderColor, title);
            foreach (var status in lines)
            {
                var line = status.Line;
                var kind = ExpansionNames.IsTools(expansion) ? OverviewStrings.Tools : OverviewStrings.Weapons;
                DrawCollectionEntry(expansion, line.CollectType, kind,
                    line.RelicIds.FirstOrDefault(id => id != 0), status.JobsComplete, line.Jobs, status.Percent);
            }

            foreach (var armor in armors)
            {
                int owned = OwnedPieces(armor, ownership);
                int total = armor.TotalPieces;
                uint iconItem = armor.AllTiers.SelectMany(tier => tier.PieceIds).FirstOrDefault(id => id != 0);
                DrawCollectionEntry(expansion, armor.LineName, OverviewStrings.Armor, iconItem, owned, total,
                    total > 0 ? (float)owned / total : 0);
            }
        }

        if (!anyMatch)
        {
            ImGui.TextUnformatted(OverviewStrings.NoRelicsMatchYourSearch);
            if (ImGui.Button(OverviewStrings.ClearSearch + "##clear_search"))
            {
                collectionSearch = string.Empty;
            }
        }
    }

    private void DrawCollectionEntry(string expansion, string name, string kind, uint itemId, int done, int total, float progress)
    {
        using var id = ImRaii.PushId($"{expansion}/{name}/{kind}");
        var size = ImGui.GetFrameHeight();
        DrawSeriesIcon(itemId, size);
        ImGui.SameLine();
        var selected = config.DetailExpansionId == expansion && config.DetailCollectType == name;
        var count = $"{done}/{total}";
        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(count).X;
        if (ImGui.Selectable($"{GameText.Name(name)}##Open", selected, ImGuiSelectableFlags.None, new Vector2(0, size)))
        {
            OpenTo(new RelicItemTarget(RelicTrackerDestinationTab.Relic, expansion, name));
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.Format(OverviewStrings.ProgressCountAndKind, done, total, kind));
        }

        ImGui.SameLine(right);
        ImGui.TextColored(done == total && total > 0 ? GoodColor : MutedColor, count);
        using var fill = ImRaii.PushColor(ImGuiCol.PlotHistogram, progress >= 1f ? GoodColor : ProgressColor);
        ImGui.ProgressBar(Math.Clamp(progress, 0f, 1f), new Vector2(-1, ImGui.GetTextLineHeight() * 0.2f), string.Empty);
    }

    private static void DrawSeriesIcon(uint itemId, float size)
    {
        var items = Svc.Data.GetExcelSheet<Item>();
        if (itemId != 0 && items.TryGetRow(itemId, out var item) && item.Icon != 0
            && Svc.Texture.TryGetFromGameIcon(new GameIconLookup(item.Icon), out var texture)
            && texture.TryGetWrap(out var wrap, out _))
        {
            ImGui.Image(wrap.Handle, new Vector2(size));
        }
        else
        {
            ImGui.Dummy(new Vector2(size));
        }
    }

    private static bool Matches(string text, string query) =>
        text.Contains(query, StringComparison.OrdinalIgnoreCase)
        || GameText.Name(text).Contains(query, StringComparison.OrdinalIgnoreCase)
        || GameText.Job(text).Contains(query, StringComparison.OrdinalIgnoreCase);

    private static int OwnedPieces(ArmorLine armor, RelicOwnership ownership) =>
        armor.AllTiers.Sum(tier => ownership.OwnedPieceCount(tier.CollectType, tier.Pieces));
}
