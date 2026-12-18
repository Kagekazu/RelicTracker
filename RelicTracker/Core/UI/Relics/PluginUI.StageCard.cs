using Genesis;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const long StagePlanRefreshMs = 5_000;

    private sealed record StagePlan(string Key, long Stamp, bool HasActions, IReadOnlyList<string> Manual);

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

    private void DrawStageCard(RelicLine line, string job, int slot, int tier, int current, int tierCount, RelicOwnership ownership)
    {
        var stepName = line.StepName(tier);
        using var card = Widgets.Card(Loc.Format(RelicsStrings.StageOfJob, tier + 1, tierCount, GameText.Name(stepName), GameText.Job(job)));
        if (ownership.IsStepDoneOrManual(line, slot, tier))
        {
            DrawStatusChip(RelicsStrings.StageFinished, StatusChipKind.Ok);
        }
        else if (tier > current)
        {
            DrawWrapped(MutedColor, Loc.Format(RelicsStrings.StageComesAfter, GameText.Name(line.StepName(current))));
        }
        else
        {
            if (StageRunnable(line, stepName, slot))
            {
                var plan = GetStagePlan(line, stepName, slot);
                DrawStagePlan(plan);
                ImGui.Spacing();
                DrawStepRunner(line, stepName, slot, StageHint(plan));
            }
            else
            {
                DrawWrapped(MutedColor, RelicsStrings.StageNotAutomated);
            }
        }
    }

    private void DrawFinishRelicButton(RelicLine line, string job, int slot, RelicOwnership ownership, bool rightAligned)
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

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(stepRunner.IsRunning ? RelicsStrings.RunnerAnotherStepIsRunning
                : wrongJob && gearset < 0 ? Loc.Format(RelicsStrings.RunnerNoGearsetFor, GameText.Job(job))
                : RelicsStrings.FinishThisRelicTooltip);
        }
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
        return stagePlan = new(key, now, actions.Count > 0, manual);
    }

    private void DrawStagePlan(StagePlan plan)
    {
        var tasks = plan.Manual.Where(entry => entry != RelicsStrings.RunnerTurnInAfterMaterials).ToArray();
        if (tasks.Length == 0)
        {
            return;
        }

        ImGui.TextColored(WarningColor, RelicsStrings.RunnerStillYours);
        for (var index = 0; index < tasks.Length; index++)
        {
            DrawBullet(tasks[index]);
            if (HelperNeededBy(tasks[index]) is { } helper
                && ImGui.Button(Loc.Format(RelicsStrings.SetUpHelper, helper) + "##setup_helper" + index))
            {
                OpenHelpers();
            }
        }
    }

    private static string? StageHint(StagePlan plan) =>
        plan.Manual.Contains(RelicsStrings.RunnerTurnInAfterMaterials) ? RelicsStrings.StageWaitsForYou
        : !plan.HasActions ? plan.Manual.Count == 0 ? RelicsStrings.StageNothingPlanned : null
        : plan.Manual.Count > 0 ? RelicsStrings.StageDoesTheRest
        : RelicsStrings.StageDoesItAll;

    // Plugin names are never translated, so the "(needs X)" ending is built in the current language and compared.
    private string? HelperNeededBy(string entry) =>
        GetHelpers().Select(helper => helper.Name)
            .FirstOrDefault(name => entry.EndsWith(Loc.Format(RelicsStrings.RunnerNeedsPlugin, string.Empty, name), StringComparison.Ordinal));

    private static void DrawWrapped(System.Numerics.Vector4 color, string text)
    {
        using (ImRaii.PushColor(ImGuiCol.Text, color))
        {
            ImGui.TextWrapped(text);
        }
    }
}
