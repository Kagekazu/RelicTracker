using Dalamud.Interface.Textures;
using Lumina.Excel.Sheets;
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

        DrawListPane("##relic_list", DrawCollection);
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
        var selected = config.DetailCollectType == name && config.DetailExpansionId == expansion;
        var finished = done == total && total > 0;
        if (DrawListEntry(itemId, GameText.Name(name), sub, finished ? $"{done}/{total} ✓" : $"{done}/{total}", finished ? GoodColor : MutedColor, selected, progress))
        {
            OpenTo(new RelicItemTarget(RelicTrackerDestinationTab.Relic, expansion, name));
        }

        Tooltip(Loc.Format(OverviewStrings.ProgressCountAndKind, done, total, kind));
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
