using Genesis;
using Lumina.Excel.Sheets;
using RelicTracker.Resources;
using RelicTracker.Resources.Overview;
using RelicTracker.Resources.Ultimates;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private readonly Dictionary<bool, string[]> overviewJobs = [];

    private void DrawOverviewTab()
    {
        using var tabs = ImRaii.TabBar("##overview_tabs");
        if (!tabs)
        {
            return;
        }

        using (var weapons = ImRaii.TabItem(OverviewStrings.Weapons + "###overview_weapons"))
        {
            if (weapons)
            {
                DrawOverviewGrid(false);
            }
        }

        using (var tools = ImRaii.TabItem(OverviewStrings.Tools + "###overview_tools"))
        {
            if (tools)
            {
                DrawOverviewGrid(true);
            }
        }

        using var ultimates = ImRaii.TabItem(UltimatesStrings.UltimateWeapons + "###overview_ultimates");
        if (ultimates)
        {
            DrawUltimatesTab();
        }
    }

    // Every stage of every weapon (or tool) line against every job; bright icons are done.
    private void DrawOverviewGrid(bool tools)
    {
        var ownership = GetOwnership();
        var lines = GetStatuses().Select(status => status.Line).Where(line => ExpansionNames.IsTools(line.Expansion) == tools).ToArray();
        if (!overviewJobs.TryGetValue(tools, out var jobs))
        {
            overviewJobs[tools] = jobs = UltimateJobRows(lines);
        }

        ImGui.TextColored(MutedColor, OverviewStrings.OverviewGridHint);

        var iconSize = ImGui.GetTextLineHeightWithSpacing() * 1.4f;
        using var table = ImRaii.Table("##overview_grid", jobs.Length + 1,
            ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollX | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingFixedFit, new(0, -1));
        if (!table)
        {
            return;
        }

        var stageWidth = lines.SelectMany(line => Enumerable.Range(0, VisibleTierCount(line)).Select(line.StepName).Append(line.CollectType))
            .Select(name => ImGui.CalcTextSize(GameText.Name(name)).X)
            .Append(ImGui.GetFontSize() * 9f)
            .Max();
        ImGui.TableSetupScrollFreeze(1, 1);
        ImGui.TableSetupColumn(OverviewStrings.OverviewStage, ImGuiTableColumnFlags.WidthFixed, stageWidth);
        foreach (var job in jobs)
        {
            ImGui.TableSetupColumn(GameText.Job(job), ImGuiTableColumnFlags.WidthFixed, Math.Max(iconSize, ImGui.CalcTextSize("WWW").X));
        }

        ImGui.TableHeadersRow();
        var items = GameText.Sheet<Item>();
        var headerBg = ImGui.ColorConvertFloat4ToU32(Theme.Colors.Accent.Dark with { W = 0.35f });
        foreach (var line in lines)
        {
            using var lineId = ImRaii.PushId(line.CollectType);
            ImGui.TableNextRow();
            ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, headerBg);
            ImGui.TableNextColumn();
            ImGui.TextColored(HeaderColor, GameText.Name(line.CollectType));
            for (var tier = 0; tier < VisibleTierCount(line); tier++)
            {
                ImGui.TableNextRow(ImGuiTableRowFlags.None, iconSize);
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(GameText.Name(line.StepName(tier)));
                foreach (var job in jobs)
                {
                    ImGui.TableNextColumn();
                    var slot = line.JobList.IndexOf(job);
                    var itemId = slot >= 0 ? line.RelicId(slot, tier) : 0;
                    if (itemId == 0 || !items.TryGetRow(itemId, out var item))
                    {
                        continue;
                    }

                    using var cell = ImRaii.PushId(tier * 100 + slot);
                    DrawSeriesIcon(itemId, iconSize, ownership.IsStepDoneOrManual(line, slot, tier) ? 1f : NotOwnedAlpha);
                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetTooltip($"{GameText.Job(job)} - {GameText.Name(line.StepName(tier))}\n{item.Name}");
                    }

                    if (ImGui.IsItemClicked())
                    {
                        OpenTo(new RelicItemTarget(RelicTrackerDestinationTab.Relic, line.Expansion, line.CollectType, job));
                        inspectedRelic = (line.CollectType, job, CharacterScope.CurrentContentId);
                        inspectedTier = tier;
                    }
                }
            }
        }
    }
}
