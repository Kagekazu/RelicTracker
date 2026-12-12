using RelicTracker.IPC;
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
        BeginPanel("stage_card");
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(HeaderColor, Loc.Format(RelicsStrings.StageOfJob, tier + 1, tierCount, GameText.Name(stepName), GameText.Job(job)));
        if (ownership.IsStepDoneOrManual(line, slot, tier))
        {
            ImGui.SameLine();
            DrawStatusChip(RelicsStrings.StageFinished, StatusChipKind.Ok);
        }
        else if (tier > current)
        {
            DrawWrapped(MutedColor, Loc.Format(RelicsStrings.StageComesAfter, GameText.Name(line.StepName(current))));
        }
        else
        {
            if (!BuysLucisTool(line, stepName, slot))
            {
                DrawMissingChip(line, stepName, slot);
            }

            if (StageRunnable(line, stepName, slot))
            {
                DrawStagePlan(GetStagePlan(line, stepName, slot));
                ImGui.Spacing();
                DrawStepRunner(line, stepName, slot);
            }
            else
            {
                DrawWrapped(MutedColor, RelicsStrings.StageNotAutomated);
            }
        }

        EndPanel();
    }

    private void DrawFinishRelicButton(RelicLine line, string job, int slot, RelicOwnership ownership, bool sameLine)
    {
        var current = slot < 0 ? int.MaxValue : CurrentStepTier(line, slot, ownership);
        if (current >= VisibleTierCount(line) || !StageRunnable(line, line.StepName(current), slot) || WaitsForFirstLucis(line, slot))
        {
            return;
        }

        var (wrongJob, gearset) = JobFor(line, line.StepName(current), job);
        if (sameLine)
        {
            ImGui.SameLine();
        }

        using (ImRaii.Disabled(stepRunner.IsRunning || (wrongJob && gearset < 0)))
        {
            if (ImGui.Button(Loc.Format(RelicsStrings.FinishThisRelicFor, GameText.Job(job)) + "##runner_chain"))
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

    private void DrawMissingChip(RelicLine line, string stepName, int slot)
    {
        if (!MogVaultIpc.IsReady)
        {
            return;
        }

        var items = GetStepItems(line, stepName, slot).Where(item => item.Depth == 0 && !item.IsPrecraft && item.Resolved).ToArray();
        if (items.Length == 0)
        {
            return;
        }

        var missing = items.Count(item => item.Owned < item.Need);
        ImGui.SameLine();
        DrawStatusChip(missing == 0 ? RelicsStrings.MaterialsReady : Loc.Format(RelicsStrings.StageMaterialsMissing, missing),
            missing == 0 ? StatusChipKind.Ok : StatusChipKind.Warn);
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

        try
        {
            var (actions, manual) = PlanStep(line, stepName, slot);
            stagePlan = new(key, now, actions.Count > 0, manual);
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[RelicTracker] Planning {Stage} failed", key);
            stagePlan = new(key, now, false, []);
        }

        return stagePlan;
    }

    private void DrawStagePlan(StagePlan plan)
    {
        if (plan.Manual.Count == 0)
        {
            DrawWrapped(plan.HasActions ? GoodColor : MutedColor, plan.HasActions ? RelicsStrings.StageNothingLeft : RelicsStrings.StageNothingPlanned);
            return;
        }

        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - PanelPadX);
        ImGui.TextColored(WarningColor, RelicsStrings.StageLeftForYou);

        for (var index = 0; index < plan.Manual.Count; index++)
        {
            ImGui.Bullet();
            ImGui.SameLine();
            ImGui.TextWrapped(plan.Manual[index]);
            if (HelperNeededBy(plan.Manual[index]) is { } helper
                && ImGui.SmallButton(Loc.Format(RelicsStrings.SetUpHelper, helper) + "##setup_helper" + index))
            {
                OpenHelpers();
            }
        }

        ImGui.PopTextWrapPos();
    }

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

    private void DrawRunnerActions()
    {
        var labels = stepRunner.Labels;
        if (labels.Count == 0)
        {
            return;
        }

        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetFontSize() * 26);
        for (var index = 0; index < labels.Count; index++)
        {
            var running = index == stepRunner.Done && stepRunner.IsRunning;
            var failed = index == stepRunner.Done && stepRunner.FailedAction is not null;
            var (mark, color) = index < stepRunner.Done ? ("✓", GoodColor)
                : running ? ("●", HeaderColor)
                : failed ? ("×", BadColor)
                : ("·", MutedColor);
            ImGui.TextColored(color, mark);
            ImGui.SameLine();
            if (running)
            {
                ImGui.TextColored(MutedColor, TimeSpan.FromMilliseconds(stepRunner.CurrentElapsedMs).ToString(@"m\:ss"));
                ImGui.SameLine();
            }

            DrawWrapped(index < stepRunner.Done || running || failed ? RelicTheme.Ivory : MutedColor, labels[index]);
        }

        ImGui.PopTextWrapPos();
        ImGui.Spacing();
    }

    private void DrawRunnerOpenRelic()
    {
        var parts = stepRunner.Key?.Split('|');
        if (parts is not { Length: >= 2 } || !int.TryParse(parts[^1], out var slot)
            || catalog.Lines.FirstOrDefault(line => line.CollectType == parts[0]) is not { } line)
        {
            return;
        }

        if (ImGui.Button(RelicsStrings.RunnerOpenRelic + "##runner_open"))
        {
            OpenTo(new RelicItemTarget(RelicTrackerDestinationTab.Relic, line.Expansion, line.CollectType, slot < line.JobList.Count ? line.JobList[slot] : null));
        }

        ImGui.SameLine();
    }
}
