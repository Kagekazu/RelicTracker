using ECommons.ExcelServices;
using Genesis;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private Job followedJob;

    private void FollowPlayerJob()
    {
        var current = PlayerJob.Current;
        if (current == Job.ADV || current == followedJob || stepRunner.IsRunning || chainLine is not null)
        {
            return;
        }

        followedJob = current;
        if (catalog.LinesFor(config.DetailExpansionId).FirstOrDefault(line => line.CollectType == config.DetailCollectType) is { } line
            && line.JobList.IndexOf(current) is >= 0 and var slot
            && current != JobOf(config.DetailJob)
            && CurrentStepTier(line, slot, GetOwnership()) < VisibleTierCount(line))
        {
            SelectJob(line, current);
        }
    }

    private int DefaultJobSlot(RelicLine line, RelicOwnership ownership) =>
        RelicStatusService.DefaultJobSlot(
            line.JobList.IndexOf(PlayerJob.Current),
            [.. line.JobList.Select((_, slot) => CurrentStepTier(line, slot, ownership))],
            VisibleTierCount(line));

    private void SelectJob(RelicLine line, Job job)
    {
        config.DetailJob = job.ToString();
        config.OnSettingChanged();
        inspectedRelic = (line.CollectType, job, CharacterScope.CurrentContentId);
        inspectedTier = null;
    }

    private static bool WrapSameLine(bool sameLine, float width, float right)
    {
        var fits = sameLine && ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + width <= right;
        if (fits)
        {
            ImGui.SameLine();
        }

        return fits;
    }
}
