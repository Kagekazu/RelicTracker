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

        ImGui.TextColored(WarningColor, RelicsStrings.RunnerStillYours);
        foreach (var line in stepRunner.Manual)
        {
            DrawRunnerRow(NotStarted, WarningColor, line.Text, Theme.Colors.Text, ImGui.GetCursorPosX() + RunnerWidth);
        }

        ImGui.Spacing();
    }

    // A fixed width: the window sizes itself to its content, so content sized to the window would never settle.
    private static float RunnerWidth => ImGui.GetFontSize() * 25;

    private static float RunnerMarkWidth => MathF.Round(ImGui.GetFontSize() * 1.5f);

    private static void DrawRunnerRow(char mark, System.Numerics.Vector4 markColor, string text, System.Numerics.Vector4 textColor, float right)
    {
        var left = ImGui.GetCursorPosX();
        var glyph = mark.ToString();
        ImGui.SetCursorPosX(left + MathF.Round((RunnerMarkWidth - ImGui.CalcTextSize(glyph).X) / 2f));
        ImGui.TextColored(markColor, glyph);
        ImGui.SameLine(left + RunnerMarkWidth);
        ImGui.PushTextWrapPos(right);
        Widgets.TextWrapped(text, textColor);
        ImGui.PopTextWrapPos();
    }

    private void DrawRunnerActions()
    {
        var labels = stepRunner.Labels;
        var total = stepRunner.Quiet.Count(quiet => !quiet);
        if (total > 1)
        {
            var finished = stepRunner.Quiet.Take(stepRunner.Done).Count(quiet => !quiet);
            ImGui.TextColored(MutedColor, Loc.Format(RelicsStrings.RunnerStepOf, Math.Min(finished + 1, total), total));
            Widgets.Bar((float)finished / total, RunnerWidth, AccentColor);
            ImGui.Spacing();
        }

        for (var index = 0; index < labels.Count; index++)
        {
            var running = index == stepRunner.Done && stepRunner.IsRunning;
            var failed = index == stepRunner.Done && stepRunner.FailedAction is not null;
            if (stepRunner.Quiet[index] && !running && !failed)
            {
                continue;
            }

            if (running)
            {
                DrawRunningAction(labels[index]);
                continue;
            }

            var (mark, color, text) = index < stepRunner.Done ? (Done, AccentColor, AccentColor)
                : failed ? ('×', BadColor, Theme.Colors.Text)
                : (NotStarted, MutedColor, MutedColor);
            DrawRunnerRow(mark, color, labels[index], text, ImGui.GetCursorPosX() + RunnerWidth);
        }

        ImGui.Spacing();
    }

    private void DrawRunningAction(string label)
    {
        var pause = MappingTheRealmIpc.MapProgress is { } mapped ? Loc.Format(RelicsStrings.RunnerMapBuilding, mapped)
            : !MappingTheRealmIpc.Pausing ? null
            : MappingTheRealmIpc.InCombat() ? RelicsStrings.RunnerTeleportAfterCombat
            : Loc.Format(RelicsStrings.RunnerTeleportIn, (MappingTheRealmIpc.PauseLeftMs + 999) / 1_000);
        var status = stepRunner.CurrentStatus ?? (pause is null ? null : string.Empty);
        var drawList = ImGui.GetWindowDrawList();
        var padding = ImGui.GetStyle().ItemSpacing.Y;
        var top = ImGui.GetCursorScreenPos();
        // The panel's height is known only after its text, but it has to be drawn behind it.
        drawList.ChannelsSplit(2);
        drawList.ChannelsSetCurrent(1);
        ImGui.Dummy(new System.Numerics.Vector2(RunnerWidth, 1f));

        var left = ImGui.GetCursorPosX();
        var elapsed = TimeSpan.FromMilliseconds(stepRunner.CurrentElapsedMs).ToString(@"m\:ss");
        var elapsedLeft = left + RunnerWidth - padding - ImGui.CalcTextSize(elapsed).X;
        ImGui.SetCursorPosX(elapsedLeft);
        ImGui.TextColored(MutedColor, elapsed);
        ImGui.SameLine(left);
        DrawRunnerRow(Started, AccentColor, label, Theme.Colors.Text, elapsedLeft - ImGui.GetStyle().ItemSpacing.X);

        if (status is not null)
        {
            ImGui.Indent(RunnerMarkWidth);
            ImGui.PushTextWrapPos(left + RunnerWidth - padding);
            var split = StatusSplit.Of(status);
            DrawRunnerStatus(pause is null ? split : split with { Now = pause }, RunnerWidth - RunnerMarkWidth - padding);
            ImGui.PopTextWrapPos();
            ImGui.Unindent(RunnerMarkWidth);
        }

        ImGui.Dummy(new System.Numerics.Vector2(RunnerWidth, 1f));
        var bottom = ImGui.GetItemRectMax();
        drawList.ChannelsSetCurrent(0);
        drawList.AddRectFilled(top, bottom, ImGui.GetColorU32(Theme.Colors.Text with { W = 0.06f }), ImGui.GetStyle().FrameRounding);
        drawList.ChannelsMerge();
    }

    private void DrawRunnerStatus(StatusSplit status, float width)
    {
        if (status.Now is { } now)
        {
            Widgets.Highlight($"{StatusSplit.Arrow} {now}", width);
        }

        foreach (var line in status.Detail.Concat(status.Intro))
        {
            Widgets.TextWrapped(line, line.TrimStart().FirstOrDefault() == Started ? Theme.Colors.Text : MutedColor);
        }

        foreach (var group in status.Groups)
        {
            ImGui.TextUnformatted(group.Title);
            Widgets.Bar(group.Fraction, width, group.Fraction >= 1f ? MutedColor : AccentColor);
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
