using RelicTracker.Resources;
using RelicTracker.Resources.Relics;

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
            if (ImGui.Button(RelicsStrings.RunnerStop + "##runner_stop"))
            {
                chainLine = null;
                stepRunner.Stop();
            }

            Tooltip(RelicsStrings.RunnerStopTooltip);

            ImGui.SameLine();
            DrawRunnerOpenRelic();
            return;
        }

        DrawStepRunnerResult();
        ImGui.Spacing();
        DrawRunnerOpenRelic();
        if (ImGui.Button(RelicsStrings.RunnerDismiss + "##runner_dismiss"))
        {
            StopStepRunner();
            RunnerWindow.IsOpen = false;
        }
    }

    // Closing the window while a run is going only hides it; the tab bar's marker brings it back.
    public void OnRunnerWindowClosed()
    {
        if (!stepRunner.IsRunning && chainLine is null)
        {
            StopStepRunner();
        }
    }

    private void DrawStepRunnerResult()
    {
        ImGui.PushTextWrapPos(0f);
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
            ImGui.TextColored(GoodColor, RelicsStrings.RunnerDone);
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

        ImGui.TextColored(HeaderColor, RelicsStrings.RunnerStillYours);
        foreach (var line in stepRunner.Manual)
        {
            ImGui.BulletText(line);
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
            if (running && stepRunner.CurrentStatus is { } status)
            {
                DrawWrapped(MutedColor, status);
            }
        }

        ImGui.PopTextWrapPos();
        ImGui.Spacing();
    }

    private void DrawRunnerOpenRelic()
    {
        var parts = stepRunner.Key?.Split('|');
        if (parts is not { Length: >= 2 } || !int.TryParse(parts[^1], out var slot)
            || catalog.Lines.FirstOrDefault(candidate => candidate.CollectType == parts[0]) is not { } line)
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
