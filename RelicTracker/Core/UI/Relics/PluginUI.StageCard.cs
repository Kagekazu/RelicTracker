using ECommons.ExcelServices;
using Genesis;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const long StagePlanRefreshMs = 5_000;

    private sealed record StagePlan(string Key, long Stamp, bool HasActions, IReadOnlyList<ManualStep> Manual, bool FarmsZone, IReadOnlyList<uint> Duties);

    private StagePlan? stagePlan;
    private bool stagePlanSawRun;

    private void InvalidateStagePlan() => stagePlan = null;

    private bool StageRunnable(RelicLine line, string stepName, int slot)
    {
        if (line.CollectType == ResplendentLine)
        {
            return ResplendentFor(line, slot) is not null;
        }

        if (!LucisToolShortcut.Applies(line))
        {
            return line.CollectType == CosmicLine || catalog.QuestsFor(line.CollectType, stepName) is not null || catalog.TradeFor(line.CollectType, stepName) is not null;
        }

        return stepName == line.StepName(0) || BuysLucisTool(line, stepName, slot) || !WaitsForFirstLucis(line, slot);
    }

    private bool WaitsForFirstLucis(RelicLine line, int slot) =>
        LucisToolShortcut.Applies(line) && !LucisToolShortcut.IsUnlocked(line, GetOwnership(), slot)
        && LucisToolShortcut.SkippedSlots(line, GetOwnership(), config.LucisFirstJob).Contains(slot);

    private void DrawStage(RelicLine line, int slot, int tier, int current, RelicOwnership ownership)
    {
        var stepName = line.StepName(tier);
        if (ownership.IsStepDoneOrManual(line, slot, tier))
        {
            DrawStatusChip(RelicsStrings.StageFinished, StatusChipKind.Ok);
        }
        else if (tier > current)
        {
            Widgets.TextWrapped(Loc.Format(RelicsStrings.StageComesAfter, GameText.Name(line.StepName(current))), MutedColor);
        }
        else
        {
            if (StageRunnable(line, stepName, slot))
            {
                var plan = GetStagePlan(line, stepName, slot);
                DrawStagePlan(plan);
                ImGui.Spacing();
                if (plan.FarmsZone)
                {
                    DrawFarmGearset(RelicsStrings.ZoneFarmAsTooltip);
                }

                DrawStepRunner(line, stepName, slot, StageHint(plan));
            }
            else
            {
                Widgets.TextWrapped(RelicsStrings.StageNotAutomated, MutedColor);
            }
        }
    }

    private void DrawFinishRelicButton(RelicLine line, Job job, int slot, RelicOwnership ownership, bool rightAligned)
    {
        var current = slot < 0 ? int.MaxValue : CurrentStepTier(line, slot, ownership);
        if (current >= VisibleTierCount(line) || !StageRunnable(line, line.StepName(current), slot) || WaitsForFirstLucis(line, slot))
        {
            return;
        }

        var (wrongJob, gearset) = JobFor(line, line.StepName(current), job);
        var label = Loc.Format(RelicsStrings.FinishThisRelicFor, GameText.Job(job));
        if (rightAligned)
        {
            var width = ImGui.CalcTextSize(label).X + (ImGui.GetStyle().FramePadding.X * 2f);
            var left = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - width;
            ImGui.SameLine();
            if (ImGui.GetCursorPosX() <= left)
            {
                ImGui.SetCursorPosX(left);
            }
            else
            {
                ImGui.NewLine();
            }
        }

        using (ImRaii.Disabled(stepRunner.IsRunning || (wrongJob && gearset < 0)))
        {
            if (ImGui.Button(label + "##runner_chain"))
            {
                chainLine = line;
                chainSlot = slot;
                chainLastTier = null;
                chainPrepared = false;
                chainManual.Clear();
                ChainTick();
            }
        }

        Widgets.Tooltip(stepRunner.IsRunning ? RelicsStrings.RunnerAnotherStepIsRunning
            : wrongJob && gearset < 0 ? Loc.Format(RelicsStrings.RunnerNoGearsetFor, GameText.Job(job))
            : RelicsStrings.FinishThisRelicTooltip, ImGuiHoveredFlags.AllowWhenDisabled);
    }

    private StagePlan GetStagePlan(RelicLine line, string stepName, int slot)
    {
        if (stepRunner.IsRunning)
        {
            stagePlanSawRun = true;
        }
        else if (stagePlanSawRun)
        {
            stagePlanSawRun = false;
            stagePlan = null;
        }

        var key = $"{line.CollectType}|{stepName}|{slot}|{CharacterScope.CurrentContentId}";
        var now = Environment.TickCount64;
        if (stagePlan is not null && stagePlan.Key == key && now - stagePlan.Stamp < StagePlanRefreshMs)
        {
            return stagePlan;
        }

        var (actions, manual) = TryPlanStep(line, stepName, slot);
        var farmsZone = GetStepItems(line, stepName, slot).Any(item => item.Need > item.Owned
            && catalog.Farming?.Occult.TryGetValue(item.ItemId, out var occult) == true && OccultPluginMissing(occult) is null);
        return stagePlan = new(key, now, actions.Count > 0, manual, farmsZone, [.. actions.Select(action => action.Duty).Where(duty => duty != 0).Distinct()]);
    }

    private void DrawStagePlan(StagePlan plan)
    {
        if (plan.Duties.Count > 0)
        {
            Widgets.TextWrapped(Loc.Format(RelicsStrings.StageRunsDuties, string.Join(", ", plan.Duties.Select(DutyName))), MutedColor);
        }

        var tasks = plan.Manual.Where(entry => entry.Kind != ManualKind.TurnInAfterMaterials).ToArray();
        if (tasks.Length == 0)
        {
            return;
        }

        ImGui.TextColored(WarningColor, RelicsStrings.RunnerStillYours);
        for (var index = 0; index < tasks.Length; index++)
        {
            DrawBullet(tasks[index].Text);
            if (tasks[index].Plugin is { } helper && GetHelpers().Any(entry => entry.Name == helper)
                && ImGui.Button(Loc.Format(RelicsStrings.SetUpHelper, helper) + "##setup_helper" + index))
            {
                OpenHelpers();
            }
        }
    }

    private static string? StageHint(StagePlan plan) =>
        plan.Manual.Any(entry => entry.Kind == ManualKind.TurnInAfterMaterials) ? RelicsStrings.StageWaitsForYou
        : !plan.HasActions ? plan.Manual.Count == 0 ? RelicsStrings.StageNothingPlanned : null
        : plan.Manual.Count > 0 ? RelicsStrings.StageDoesTheRest
        : RelicsStrings.StageDoesItAll;
}
