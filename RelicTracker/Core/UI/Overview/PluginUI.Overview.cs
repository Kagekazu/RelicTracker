using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Lumina.Excel.Sheets;
using Genesis;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Overview;
using System.Numerics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private readonly Dictionary<string, string?> listStates = [];
    private (RelicOwnership? Ownership, string? Job) listStatesFor;

    private void DrawRelicsTab()
    {
        if (DrawCatalogLoadError())
        {
            return;
        }

        var listWidth = Math.Min(ImGui.GetFontSize() * 17f, ImGui.GetContentRegionAvail().X * 0.38f);
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Colors.Track with { W = Theme.Colors.Track.W * 0.5f }))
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

        if (!MogVaultIpc.IsReady)
        {
            ImGui.TextWrapped(OverviewStrings.MogVaultIsOffShowingSavedProgress);
        }

        using var scroll = ImRaii.Child("##CollectionScroll", new(0, -1), false);
        if (!scroll)
        {
            return;
        }

        var weapons = statuses.Where(status => !ExpansionNames.IsTools(status.Line.Expansion)).ToArray();
        var tools = statuses.Where(status => ExpansionNames.IsTools(status.Line.Expansion)).ToArray();
        var armors = catalog.Expansions.SelectMany(catalog.ArmorLinesFor).ToArray();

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
    }

    private static void DrawGroupHeader(string title)
    {
        ImGui.Spacing();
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

    private void DrawCollectionEntry(
        string expansion, string name, string kind, uint itemId, int done, int total, float progress, string? sub)
    {
        using var id = ImRaii.PushId($"{expansion}/{name}/{kind}");
        var scale = ImGuiHelpers.GlobalScale;
        var padding = 8f * scale;
        var icon = 28f * scale;
        var bar = 4f * scale;
        var selected = config.DetailCollectType == name && config.DetailExpansionId == expansion;
        var finished = done == total && total > 0;
        var count = finished ? $"{done}/{total} ✓" : $"{done}/{total}";
        var title = GameText.Name(name);
        var start = ImGui.GetCursorPos();
        var left = start.X + padding + icon + padding;
        var end = start.X + ImGui.GetContentRegionAvail().X - padding;
        var right = end - ImGui.CalcTextSize(count).X;
        var titleWidth = Math.Max(icon, right - padding - left);
        var titleHeight = ImGui.CalcTextSize(title, false, titleWidth).Y;
        var subHeight = sub is null ? 0f : ImGui.CalcTextSize(sub, false, end - left).Y;
        var content = Math.Max(icon, titleHeight + subHeight);
        if (Widgets.ListRow("##Open", content + (padding * 2f) + bar, selected))
        {
            OpenTo(new RelicItemTarget(RelicTrackerDestinationTab.Relic, expansion, name));
        }

        Tooltip(Loc.Format(OverviewStrings.ProgressCountAndKind, done, total, kind));
        var after = ImGui.GetCursorPos();
        ImGui.SetCursorPos(start + new Vector2(padding));
        DrawSeriesIcon(itemId, icon);
        ImGui.SetCursorPos(new Vector2(left, start.Y + padding + (sub is null ? (content - titleHeight) / 2f : 0f)));
        ImGui.PushTextWrapPos(left + titleWidth);
        ImGui.TextUnformatted(title);
        ImGui.PopTextWrapPos();
        if (sub is not null)
        {
            ImGui.SetCursorPos(new Vector2(left, start.Y + padding + titleHeight));
            ImGui.PushTextWrapPos(end);
            ImGui.TextColored(MutedColor, sub);
            ImGui.PopTextWrapPos();
        }

        ImGui.SetCursorPos(new Vector2(right, start.Y + padding + (sub is null ? (content - ImGui.GetTextLineHeight()) / 2f : 0f)));
        ImGui.TextColored(finished ? GoodColor : MutedColor, count);
        ImGui.SetCursorPos(new Vector2(start.X + padding, start.Y + padding + content + (padding / 2f)));
        Widgets.Bar(progress, end - start.X - padding, progress >= 1f ? GoodColor : ProgressColor);
        ImGui.SetCursorPos(after);
    }

    private static void DrawSeriesIcon(uint itemId, float size, float alpha = 1f)
    {
        var items = Svc.Data.GetExcelSheet<Item>();
        if (itemId != 0 && items.TryGetRow(itemId, out var item) && item.Icon != 0
            && Svc.Texture.TryGetFromGameIcon(new GameIconLookup(item.Icon), out var texture)
            && texture.TryGetWrap(out var wrap, out _))
        {
            ImGui.Image(wrap.Handle, new Vector2(size), Vector2.Zero, Vector2.One, new Vector4(1f, 1f, 1f, alpha));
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
