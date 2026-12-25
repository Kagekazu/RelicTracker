using Genesis;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    public void DrawRunnerWindow()
    {
        if (stepRunner.Key is null)
        {
            ImGui.TextColored(MutedColor, RelicsStrings.RunnerIdle);
            return;
        }

        ImGui.TextColored(HeaderColor, stepRunnerTitle);
        DrawRunnerActions();
        if (stepRunner.IsRunning)
        {
            DrawStepRunnerManual();
            if (Widgets.DangerButton(RelicsStrings.RunnerStop + "##runner_stop"))
            {
                chainLine = null;
                stepRunner.Stop();
            }

            Widgets.Tooltip(RelicsStrings.RunnerStopTooltip);

            ImGui.SameLine();
            DrawRunnerOpenRelic();
            return;
        }

        DrawStepRunnerResult();
        ImGui.Spacing();
        DrawRunnerRestart();
        if (ImGui.Button(RelicsStrings.RunnerDismiss + "##runner_dismiss"))
        {
            StopStepRunner();
            RunnerWindow.IsOpen = false;
        }
    }

    public void OnRunnerWindowClosed()
    {
        if (!stepRunner.IsRunning && chainLine is null)
        {
            StopStepRunner();
        }
    }

    private void DrawStepRunnerResult()
    {
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + RunnerWidth);
        if (stepRunner.FailedAction is { } failed)
        {
            ImGui.TextColored(BadColor, stepRunner.Error is { } error
                ? Loc.Format(RelicsStrings.RunnerStoppedAtBecause, failed, error)
                : Loc.Format(RelicsStrings.RunnerStoppedAt, failed));
            if (stepRunner.Key?.StartsWith("materials|", StringComparison.Ordinal) != true)
            {
                ImGui.TextColored(MutedColor, RelicsStrings.RunnerFixThenRetry);
            }
        }
        else if (stepRunner.Finished)
        {
            ImGui.TextColored(HeaderColor, RelicsStrings.RunnerDone);
        }

        ImGui.PopTextWrapPos();
        DrawStepRunnerManual();
    }

    private void DrawStepRunnerManual()
    {
        if (stepRunner.Manual.Count == 0)
        {
            return;
        }

        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + RunnerWidth);
        ImGui.TextColored(WarningColor, RelicsStrings.RunnerStillYours);
        foreach (var line in stepRunner.Manual)
        {
            ImGui.Bullet();
            ImGui.SameLine();
            ImGui.TextUnformatted(line.Text);
        }

        ImGui.PopTextWrapPos();
    }

    // A fixed width: the window sizes itself to its content, so content sized to the window would never settle.
    private static float RunnerWidth => ImGui.GetFontSize() * 25;

    private void DrawRunnerActions()
    {
        var labels = stepRunner.Labels;
        for (var index = 0; index < labels.Count; index++)
        {
            var running = index == stepRunner.Done && stepRunner.IsRunning;
            var failed = index == stepRunner.Done && stepRunner.FailedAction is not null;
            if (stepRunner.Quiet[index] && !running && !failed)
            {
                continue;
            }

            var (mark, color) = index < stepRunner.Done ? (Done, AccentColor)
                : running ? (Started, AccentColor)
                : failed ? ('×', BadColor)
                : (NotStarted, MutedColor);
            var left = ImGui.GetCursorPosX();
            var elapsed = running ? TimeSpan.FromMilliseconds(stepRunner.CurrentElapsedMs).ToString(@"m\:ss") : string.Empty;
            var elapsedLeft = left + RunnerWidth - ImGui.CalcTextSize(elapsed).X;
            if (running)
            {
                ImGui.SetCursorPosX(elapsedLeft);
                ImGui.TextColored(MutedColor, elapsed);
                ImGui.SameLine(left);
            }

            ImGui.TextColored(color, mark.ToString());
            ImGui.SameLine();
            ImGui.PushTextWrapPos(elapsedLeft - ImGui.GetStyle().ItemSpacing.X);
            Widgets.TextWrapped(labels[index], running || failed ? Theme.Colors.Text : MutedColor);
            ImGui.PopTextWrapPos();
            var pause = !running ? null
                : MappingTheRealmIpc.MapProgress is { } mapped ? Loc.Format(RelicsStrings.RunnerMapBuilding, mapped)
                : !MappingTheRealmIpc.Pausing ? null
                : MappingTheRealmIpc.InCombat() ? RelicsStrings.RunnerTeleportAfterCombat
                : Loc.Format(RelicsStrings.RunnerTeleportIn, (MappingTheRealmIpc.PauseLeftMs + 999) / 1_000);
            if (running && (stepRunner.CurrentStatus ?? (pause is null ? null : string.Empty)) is { } status)
            {
                ImGui.PushTextWrapPos(left + RunnerWidth);
                var split = StatusSplit.Of(status);
                DrawRunnerStatus(pause is null ? split : split with { Now = pause });
                ImGui.PopTextWrapPos();
            }
        }

        ImGui.Spacing();
    }

    private void DrawRunnerStatus(StatusSplit status)
    {
        if (status.Now is { } now)
        {
            Widgets.Highlight($"{StatusSplit.Arrow} {now}", RunnerWidth);
        }

        foreach (var line in status.Detail.Concat(status.Intro))
        {
            Widgets.TextWrapped(line, line.TrimStart().FirstOrDefault() == Started ? Theme.Colors.Text : MutedColor);
        }

        foreach (var group in status.Groups)
        {
            ImGui.TextUnformatted(group.Title);
            Widgets.Bar(group.Fraction, RunnerWidth, group.Fraction >= 1f ? MutedColor : AccentColor);
            if (config.ShowRunnerTargets)
            {
                using var indent = ImRaii.PushIndent();
                foreach (var target in group.Targets.Where(target => target.Length > 1))
                {
                    DrawMarked(target[0], target[1..].TrimStart());
                }
            }
        }

        if (status.Groups.Count == 0)
        {
            return;
        }

        ImGui.SetNextItemOpen(config.ShowRunnerTargets);
        var label = config.ShowRunnerTargets ? RelicsStrings.RunnerHideTargets : RelicsStrings.RunnerShowTargets;
        if (ImGui.TreeNodeEx(label + "###runner_targets", ImGuiTreeNodeFlags.NoTreePushOnOpen) != config.ShowRunnerTargets)
        {
            config.ShowRunnerTargets = !config.ShowRunnerTargets;
            config.OnSettingChanged();
        }
    }

    private (RelicLine Line, int Slot)? RunnerRelic()
    {
        var parts = stepRunner.Key?.Split('|');
        return parts is { Length: >= 2 } && int.TryParse(parts[^1], out var slot)
            && catalog.Lines.FirstOrDefault(candidate => candidate.CollectType == parts[0]) is { } line
                ? (line, slot)
                : null;
    }

    private void DrawRunnerRestart()
    {
        if (RunnerRelic() is not var (line, slot) || slot >= line.JobList.Count)
        {
            return;
        }

        var job = line.JobList[slot];
        var ownership = GetOwnership();
        var tier = CurrentStepTier(line, slot, ownership);
        if (tier < VisibleTierCount(line) && line.StepName(tier) is var stepName && StageRunnable(line, stepName, slot))
        {
            var (wrongJob, gearset) = JobFor(line, stepName, job);
            using (ImRaii.Disabled(wrongJob && gearset < 0))
            {
                if (Widgets.PrimaryButton(RelicsStrings.DoThisStep + "##runner_again"))
                {
                    chainLine = null;
                    StartStage(line, stepName, slot, withTurnIn: true, $"{GameText.Name(stepName)} ({GameText.Job(job)})");
                }
            }

            ImGui.SameLine();
        }

        DrawFinishRelicButton(line, job, slot, ownership, rightAligned: false);
        ImGui.SameLine();
    }

    private void DrawRunnerOpenRelic()
    {
        if (RunnerRelic() is not var (line, slot))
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
