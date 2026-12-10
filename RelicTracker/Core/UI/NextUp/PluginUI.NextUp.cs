using RelicTracker.Resources;
using RelicTracker.Resources.Relics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const long PlanCacheMs = 10_000;
    private readonly Dictionary<string, (long At, List<string> Actions, List<string> Manual)> planCache = new(StringComparer.Ordinal);

    private static string RelicKey(RelicLine line, string job) => $"{line.CollectType}|{job}";

    // Planning reads inventory, quests and every helper plugin, so it's cached; inventory changes and a timer refresh it.
    private (List<string> Actions, List<string> Manual) PlanSummary(RelicLine line, int slot, int tier)
    {
        var key = $"{line.CollectType}|{slot}|{tier}";
        var now = Environment.TickCount64;
        if (planCache.TryGetValue(key, out var cached) && now - cached.At < PlanCacheMs)
        {
            return (cached.Actions, cached.Manual);
        }

        var (actions, manual) = PlanStep(line, line.StepName(tier), slot);
        List<string> labels = [.. actions.Select(action => action.Label)];
        planCache[key] = (now, labels, manual);
        return (labels, manual);
    }

    private static string SummaryLine(List<string> actions, List<string> manual) =>
        actions.Count > 0 ? Loc.Format(RelicsStrings.NextUpNext, actions[0], actions.Count - 1)
        : manual.Count > 0 ? Loc.Format(RelicsStrings.NextUpNeedsYou, manual[0])
        : RelicsStrings.NextUpNothingToRun;

    private void DrawNextUpTab()
    {
        if (DrawCatalogLoadError())
        {
            return;
        }

        var progress = config.CurrentCharacterProgress();
        var ownership = GetOwnership();
        List<(RelicLine Line, int Slot, int Tier, int Tiers)> rows = [];
        foreach (var line in catalog.Lines)
        {
            var tiers = VisibleTierCount(line);
            for (var slot = 0; slot < line.JobList.Count; slot++)
            {
                var key = RelicKey(line, line.JobList[slot]);
                var tier = CurrentStepTier(line, slot, ownership);
                var started = tier > 0 && tier < tiers && !progress.HiddenRelics.Contains(key);
                if (tier < tiers && (started || progress.PinnedRelics.Contains(key)))
                {
                    rows.Add((line, slot, tier, tiers));
                }
            }
        }

        if (rows.Count == 0)
        {
            ImGui.TextWrapped(RelicsStrings.NextUpEmpty);
            return;
        }

        using var scroll = ImRaii.Child("##next_up", new(0, -1), false);
        if (!scroll)
        {
            return;
        }

        foreach (var (line, slot, tier, tiers) in rows)
        {
            DrawNextUpRow(line, slot, tier, tiers, progress);
        }
    }

    private void DrawNextUpRow(RelicLine line, int slot, int tier, int tiers, CharacterProgress progress)
    {
        var job = line.JobList[slot];
        var key = RelicKey(line, job);
        var stepName = line.StepName(tier);
        using var id = ImRaii.PushId(key);
        if (!BeginPanel($"next_{key}"))
        {
            return;
        }

        var (actions, manual) = PlanSummary(line, slot, tier);
        var open = ImGui.TreeNodeEx($"{GameText.Name(line.CollectType)} ({GameText.Job(job)})###row", ImGuiTreeNodeFlags.SpanAvailWidth);
        ImGui.SameLine();
        ImGui.TextColored(MutedColor, Loc.Format(RelicsStrings.NextUpStage, tier + 1, tiers, GameText.Name(stepName)));
        ImGui.SameLine();
        if (ImGui.SmallButton(RelicsStrings.NextUpOpen + "##open"))
        {
            OpenTo(new RelicItemTarget(RelicTrackerDestinationTab.Relic, line.Expansion, line.CollectType, job));
        }

        ImGui.SameLine();
        var pinned = progress.PinnedRelics.Contains(key);
        if (ImGui.SmallButton((pinned ? RelicsStrings.NextUpUnpin : RelicsStrings.NextUpHide) + "##hide"))
        {
            progress.PinnedRelics.Remove(key);
            progress.HiddenRelics.Add(key);
            config.OnSettingChanged();
        }

        ImGui.TextColored(manual.Count > 0 && actions.Count == 0 ? WarningColor : MutedColor, SummaryLine(actions, manual));
        DrawStepRunner(line, stepName, slot);
        if (open)
        {
            foreach (var action in actions)
            {
                ImGui.BulletText(action);
            }

            foreach (var item in manual)
            {
                using (ImRaii.PushColor(ImGuiCol.Text, WarningColor))
                {
                    ImGui.BulletText(item);
                }
            }

            ImGui.TreePop();
        }

        EndPanel();
    }

    private void DrawPinButton(RelicLine line, string job)
    {
        var progress = config.CurrentCharacterProgress();
        var key = RelicKey(line, job);
        var pinned = progress.PinnedRelics.Contains(key);
        if (ImGui.SmallButton((pinned ? RelicsStrings.NextUpUnpin : RelicsStrings.NextUpPin) + "##pin"))
        {
            if (pinned)
            {
                progress.PinnedRelics.Remove(key);
            }
            else
            {
                progress.PinnedRelics.Add(key);
                progress.HiddenRelics.Remove(key);
            }

            config.OnSettingChanged();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(RelicsStrings.NextUpPinTooltip);
        }
    }
}
