using ECommons.ExcelServices;
using Genesis;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;

namespace RelicTracker;

public sealed partial class PluginUI
{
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
