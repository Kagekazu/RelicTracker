using Genesis;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private int DefaultJobSlot(RelicLine line, RelicOwnership ownership) =>
        RelicStatusService.DefaultJobSlot(
            EnglishJobs.Current is { } job ? line.JobList.IndexOf(job) : -1,
            [.. line.JobList.Select((_, slot) => CurrentStepTier(line, slot, ownership))],
            VisibleTierCount(line));

    private void SelectJob(RelicLine line, string job)
    {
        config.DetailJob = job;
        config.OnSettingChanged();
        inspectedRelic = (line.CollectType, job, CharacterScope.CurrentContentId);
        inspectedTier = null;
    }

    // Job chips, the optional job x stage table, then the picked job's stages; returns the stage to show.
    private int DrawJobPicker(RelicLine line, IReadOnlyList<string> jobs, int slot, int selected, RelicOwnership ownership)
    {
        var tiers = VisibleTierCount(line);
        var picked = config.DetailJob;
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        for (var row = 0; row < jobs.Count; row++)
        {
            var next = CurrentStepTier(line, row, ownership);
            var name = GameText.Job(jobs[row]);
            var label = next >= tiers ? $"{name} ✓" : next == 0 ? name : $"{name} {next + 1}/{tiers}";
            WrapSameLine(row > 0, ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2, right);
            using (ImRaii.PushColor(ImGuiCol.Button, Theme.Colors.ControlActive, row == slot))
            using (ImRaii.PushColor(ImGuiCol.Text, row == slot ? Theme.Colors.Accent.Bright : next >= tiers ? GoodColor : next == 0 ? MutedColor : Theme.Colors.Text))
            {
                if (ImGui.Button(label + "##job_chip" + row))
                {
                    SelectJob(line, jobs[row]);
                    selected = Math.Min(next, tiers - 1);
                }
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(Loc.Format(RelicsStrings.JobOpensCurrentStage, name));
            }
        }

        if (config.DetailJob != picked)
        {
            return selected;
        }

        ImGui.Spacing();
        var current = CurrentStepTier(line, slot, ownership);
        for (var tier = 0; tier < tiers; tier++)
        {
            var done = ownership.IsStepDoneOrManual(line, slot, tier);
            var label = done ? $"✓ {GameText.Name(line.StepName(tier))}" : tier == current ? $"● {GameText.Name(line.StepName(tier))}" : GameText.Name(line.StepName(tier));
            var width = ImGui.CalcTextSize(label).X;
            if (tier > 0)
            {
                WrapSameLine(true, ImGui.CalcTextSize("›").X, right);
                ImGui.TextColored(MutedColor, "›");
            }

            WrapSameLine(tier > 0, width, right);
            using (ImRaii.PushColor(ImGuiCol.Text, done ? GoodColor : tier == current ? WarningColor : MutedColor))
            {
                if (ImGui.Selectable(label + "##stage" + tier, tier == selected, ImGuiSelectableFlags.None, new(width, 0)))
                {
                    inspectedTier = tier == current ? null : tier;
                    selected = tier;
                }
            }
        }

        var showTable = config.ShowJobStageTable;
        if (ImGui.GetItemRectMax().X + ImGui.GetFrameHeight() * 2.5f + ImGui.CalcTextSize(RelicsStrings.AllJobsTable).X <= right)
        {
            ImGui.SameLine(0, ImGui.GetFrameHeight());
        }

        if (ImGui.Checkbox(RelicsStrings.AllJobsTable + "##all_jobs_table", ref showTable))
        {
            config.ShowJobStageTable = showTable;
            config.OnSettingChanged();
        }

        if (showTable)
        {
            selected = DrawJobStageTable(line, jobs, slot, selected, ownership);
        }

        ImGui.Spacing();
        return selected;
    }

    private static void WrapSameLine(bool sameLine, float width, float right)
    {
        if (sameLine && ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + width <= right)
        {
            ImGui.SameLine();
        }
    }
}
