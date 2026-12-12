using Dalamud.Interface.Textures;
using Lumina.Excel.Sheets;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Overview;
using RelicTracker.Resources.Ultimates;
using System.Numerics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const string UltimatesEntry = "Ultimate weapons";

    private string collectionSearch = string.Empty;
    private readonly Dictionary<string, string?> listStates = [];
    private (RelicOwnership? Ownership, string? Job) listStatesFor;
    private (RelicOwnership? Ownership, int Owned) ultimatesOwned;
    private bool restoreCollectionScroll;

    private void DrawRelicsTab()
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
                DrawCollection();
            }
        }

        ImGui.SameLine();
        using var detail = ImRaii.Child("##relic_detail", new(0, -1), false);
        if (detail)
        {
            DrawRelicTab();
        }
    }

    private void DrawCollection()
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

        using var scroll = ImRaii.Child("##CollectionScroll", new(0, -1), false);
        if (!scroll)
        {
            return;
        }

        if (restoreCollectionScroll)
        {
            ImGui.SetScrollY(0);
            restoreCollectionScroll = false;
        }

        var weapons = statuses.Where(status => !ExpansionNames.IsTools(status.Line.Expansion) && LineMatches(status.Line, query)).ToArray();
        var tools = statuses.Where(status => ExpansionNames.IsTools(status.Line.Expansion) && LineMatches(status.Line, query)).ToArray();
        var armors = catalog.Expansions.SelectMany(catalog.ArmorLinesFor).Where(armor => ExpansionMatches(armor.Expansion, query)
            || Matches(armor.LineName, query) || armor.Sets.Any(set => Matches(set.Name, query))).ToArray();

        DrawLineGroup(OverviewStrings.Weapons, weapons, ownership, withExpansion: true);
        DrawLineGroup(OverviewStrings.Tools, tools, ownership, withExpansion: false);
        if (armors.Length > 0)
        {
            DrawGroupHeader(OverviewStrings.Armor);
            foreach (var armor in armors)
            {
                int owned = OwnedPieces(armor, ownership);
                int total = armor.TotalPieces;
                uint iconItem = armor.AllTiers.SelectMany(tier => tier.PieceIds).FirstOrDefault(id => id != 0);
                DrawCollectionEntry(armor.Expansion, armor.LineName, $"{OverviewStrings.Armor} · {GameText.Expansion(armor.Expansion)}", iconItem, owned, total,
                    total > 0 ? (float)owned / total : 0, GameText.Expansion(armor.Expansion));
            }
        }

        var ultimates = catalog.UltimateLines;
        bool Shown(string label) => query.Length == 0 || label.Contains(query, StringComparison.OrdinalIgnoreCase);
        var showUltimates = ultimates.Count > 0 && Shown(UltimatesStrings.UltimateWeapons);
        var showWeaponsGrid = Shown(OverviewStrings.WeaponsOverview);
        var showToolsGrid = Shown(OverviewStrings.ToolsOverview);
        if (showUltimates || showWeaponsGrid || showToolsGrid)
        {
            DrawGroupHeader(OverviewStrings.OtherGroup);
        }

        if (showWeaponsGrid)
        {
            DrawOverviewEntry(WeaponsOverviewEntry, OverviewStrings.WeaponsOverview, statuses.Where(status => !ExpansionNames.IsTools(status.Line.Expansion)).ToArray());
        }

        if (showToolsGrid)
        {
            DrawOverviewEntry(ToolsOverviewEntry, OverviewStrings.ToolsOverview, statuses.Where(status => ExpansionNames.IsTools(status.Line.Expansion)).ToArray());
        }

        if (showUltimates)
        {
            if (!ReferenceEquals(ultimatesOwned.Ownership, ownership))
            {
                ultimatesOwned = (ownership, ultimates.Sum(line => Enumerable.Range(0, line.Jobs).Count(slot => ownership.IsStepDone(line, slot, 0))));
            }

            var owned = ultimatesOwned.Owned;
            var total = ultimates.Sum(line => line.Jobs);
            DrawCollectionEntry(string.Empty, UltimatesEntry, OverviewStrings.OtherGroup, ultimates[0].RelicIds.FirstOrDefault(id => id != 0),
                owned, total, total > 0 ? (float)owned / total : 0, null, UltimatesStrings.UltimateWeapons, () => SelectEntry(UltimatesEntry));
        }

        if (weapons.Length + tools.Length + armors.Length == 0 && !showUltimates && !showWeaponsGrid && !showToolsGrid)
        {
            ImGui.TextUnformatted(OverviewStrings.NoRelicsMatchYourSearch);
            if (ImGui.Button(OverviewStrings.ClearSearch + "##clear_search"))
            {
                collectionSearch = string.Empty;
            }
        }
    }

    private void SelectEntry(string entry)
    {
        config.DetailCollectType = entry;
        config.OnSettingChanged();
    }

    private void DrawOverviewEntry(string entry, string label, IReadOnlyList<RelicLineStatus> lines)
    {
        var done = lines.Sum(status => status.StepsDone);
        var total = lines.Sum(status => status.StepsTotal);
        DrawCollectionEntry(string.Empty, entry, OverviewStrings.OtherGroup, lines.Count > 0 ? lines[0].Line.RelicIds.FirstOrDefault(id => id != 0) : 0,
            done, total, total > 0 ? (float)done / total : 0, null, label, () => SelectEntry(entry));
    }

    private static void DrawGroupHeader(string title)
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(HeaderColor, title);
    }

    private void DrawLineGroup(string title, IReadOnlyList<RelicLineStatus> lines, RelicOwnership ownership, bool withExpansion)
    {
        if (lines.Count == 0)
        {
            return;
        }

        var key = (ownership, EnglishJobs.Current);
        if (listStatesFor != key)
        {
            listStates.Clear();
            listStatesFor = key;
        }

        DrawGroupHeader(title);
        foreach (var status in lines)
        {
            var line = status.Line;
            if (!listStates.TryGetValue(line.CollectType, out var state))
            {
                listStates[line.CollectType] = state = ListState(status, ownership);
            }

            var expansion = GameText.Expansion(line.Expansion);
            DrawCollectionEntry(line.Expansion, line.CollectType, withExpansion ? $"{title} · {expansion}" : title,
                line.RelicIds.FirstOrDefault(id => id != 0), status.JobsComplete, line.Jobs, status.Percent,
                state ?? (withExpansion ? expansion : null));
        }
    }

    private string? ListState(RelicLineStatus status, RelicOwnership ownership)
    {
        var line = status.Line;
        if (status.StepsDone == 0 || status.JobsComplete >= line.Jobs)
        {
            return null;
        }

        var slot = DefaultJobSlot(line, ownership);
        var tier = slot < line.JobList.Count ? CurrentStepTier(line, slot, ownership) : int.MaxValue;
        return tier >= VisibleTierCount(line)
            ? null
            : Loc.Format(string.Equals(EnglishJobs.Current, line.JobList[slot], StringComparison.Ordinal) ? OverviewStrings.ListYouAt : OverviewStrings.ListFurthestAt,
                GameText.Job(line.JobList[slot]), GameText.Name(line.StepName(tier)));
    }

    private static bool LineMatches(RelicLine line, string query) =>
        ExpansionMatches(line.Expansion, query) || Matches(line.CollectType, query) || line.JobList.Any(job => Matches(job, query));

    private static bool ExpansionMatches(string expansion, string query) =>
        Matches(GameText.Expansion(expansion), query) || Matches(ExpansionNames.LongName(expansion), query) || Matches(expansion, query);

    private void DrawCollectionEntry(
        string expansion, string name, string kind, uint itemId, int done, int total, float progress, string? sub, string? label = null, System.Action? open = null)
    {
        using var id = ImRaii.PushId($"{expansion}/{name}/{kind}");
        var lineHeight = ImGui.GetTextLineHeight();
        var height = sub is null ? ImGui.GetFrameHeight() : lineHeight * 2 + ImGui.GetStyle().ItemSpacing.Y;
        var selected = config.DetailCollectType == name && (open is not null || config.DetailExpansionId == expansion);
        var finished = done == total && total > 0;
        var count = finished ? $"{done}/{total} ✓" : $"{done}/{total}";
        var icon = ImGui.GetFrameHeight();
        var start = ImGui.GetCursorPos();
        var right = start.X + ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(count).X;
        if (ImGui.Selectable("##Open", selected, ImGuiSelectableFlags.None, new Vector2(0, height)))
        {
            if (open is not null)
            {
                open();
            }
            else
            {
                OpenTo(new RelicItemTarget(RelicTrackerDestinationTab.Relic, expansion, name));
            }
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(Loc.Format(OverviewStrings.ProgressCountAndKind, done, total, kind));
        }

        var after = ImGui.GetCursorPos();
        var textTop = start.Y + (sub is null ? (height - lineHeight) / 2 : 0);
        ImGui.SetCursorPos(start);
        DrawSeriesIcon(itemId, icon);
        ImGui.SetCursorPos(new Vector2(start.X + icon + ImGui.GetStyle().ItemSpacing.X, textTop));
        ImGui.TextUnformatted(label ?? GameText.Name(name));
        if (sub is not null)
        {
            ImGui.SetCursorPosX(start.X + icon + ImGui.GetStyle().ItemSpacing.X);
            ImGui.TextColored(MutedColor, sub);
        }

        ImGui.SetCursorPos(new Vector2(right, textTop));
        ImGui.TextColored(finished ? GoodColor : MutedColor, count);
        ImGui.SetCursorPos(after);
        using var fill = ImRaii.PushColor(ImGuiCol.PlotHistogram, progress >= 1f ? GoodColor : ProgressColor);
        ImGui.ProgressBar(Math.Clamp(progress, 0f, 1f), new Vector2(-1, lineHeight * 0.2f), string.Empty);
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
