using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const long StagePlanRefreshMs = 5_000;

    private static readonly string[] HelperNames =
    [
        "MogVault", "Artisan", "Knightshopper", "Gather & Chill", "Questionable", "MappingTheRealm", "TextAdvance",
        "Boss Mod", "BOCCHI", "WahTools", "AutoDuty", "Ice's Cosmic Exploration",
    ];

    private sealed record StagePlan(string Key, long Stamp, IReadOnlyList<string> Actions, IReadOnlyList<string> Manual);

    private StagePlan? stagePlan;
    private bool stagePlanSawRun;

    private void InvalidateStagePlan() => stagePlan = null;

    private bool StageRunnable(RelicLine line, string stepName, int slot)
    {
        if (!LucisToolShortcut.Applies(line))
        {
            return line.CollectType == CosmicLine || catalog.QuestsFor(line.CollectType, stepName) is not null || catalog.TradeFor(line.CollectType, stepName) is not null;
        }

        var ownership = GetOwnership();
        return stepName != line.StepName(0)
            && !LucisToolShortcut.IsUnlocked(line, ownership, slot)
            && !LucisToolShortcut.SkippedSlots(line, ownership, config.LucisFirstJob).Contains(slot);
    }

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
            DrawMissingChip(line, stepName, slot);
            if (StageRunnable(line, stepName, slot))
            {
                DrawStagePlan(GetStagePlan(line, stepName, slot, job));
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

    private void DrawFinishRelicButton(RelicLine line, string job, int slot, RelicOwnership ownership)
    {
        var current = slot < 0 ? int.MaxValue : CurrentStepTier(line, slot, ownership);
        if (current >= VisibleTierCount(line) || !StageRunnable(line, line.StepName(current), slot))
        {
            return;
        }

        var (wrongJob, gearset) = JobFor(line, line.StepName(current), job);
        ImGui.SameLine();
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

    private StagePlan GetStagePlan(RelicLine line, string stepName, int slot, string job)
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
            List<string> labels = [.. actions.Select(action => action.Label)];
            var (wrongJob, gearset) = JobFor(line, stepName, job);
            if (wrongJob && gearset >= 0)
            {
                labels.Insert(0, Loc.Format(RelicsStrings.RunnerSwitchJob, GameText.Job(job)));
            }

            stagePlan = new(key, now, labels, manual);
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[RelicTracker] Planning {Stage} failed", key);
            stagePlan = new(key, now, [], []);
        }

        return stagePlan;
    }

    private void DrawStagePlan(StagePlan plan)
    {
        if (plan.Actions.Count == 0 && plan.Manual.Count == 0)
        {
            DrawWrapped(MutedColor, RelicsStrings.StageNothingPlanned);
            return;
        }

        var spacing = ImGui.GetStyle().ItemSpacing.X * 2;
        var avail = ImGui.GetContentRegionAvail().X - PanelPadX;
        var sideBySide = avail >= ImGui.GetFontSize() * 30;
        var width = sideBySide ? (avail - spacing) / 2 : avail;
        var left = ImGui.GetCursorPosX();

        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(left + width);
        ImGui.TextColored(HeaderColor, RelicsStrings.StageReliquaryDoes);
        if (plan.Actions.Count == 0)
        {
            DrawWrapped(MutedColor, RelicsStrings.StageNothingAutomated);
        }

        for (var index = 0; index < plan.Actions.Count; index++)
        {
            ImGui.TextWrapped($"{index + 1}. {plan.Actions[index]}");
        }

        ImGui.PopTextWrapPos();
        ImGui.EndGroup();

        if (sideBySide)
        {
            ImGui.SameLine(left + width + spacing);
        }
        else
        {
            ImGui.Spacing();
        }

        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
        ImGui.TextColored(WarningColor, RelicsStrings.StageLeftForYou);
        if (plan.Manual.Count == 0)
        {
            DrawWrapped(GoodColor, RelicsStrings.StageNothingLeft);
        }

        for (var index = 0; index < plan.Manual.Count; index++)
        {
            ImGui.Bullet();
            ImGui.SameLine();
            ImGui.TextWrapped(plan.Manual[index]);
            if (HelperNeededBy(plan.Manual[index]) is { } helper
                && ImGui.SmallButton(Loc.Format(RelicsStrings.SetUpHelper, helper) + "##setup_helper" + index))
            {
                OpenSetup();
            }
        }

        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
    }

    // Plugin names are never translated, so the "(needs X)" ending is built in the current language and compared.
    private static string? HelperNeededBy(string entry) =>
        HelperNames.FirstOrDefault(name => entry.EndsWith(Loc.Format(RelicsStrings.RunnerNeedsPlugin, string.Empty, name), StringComparison.Ordinal));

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
