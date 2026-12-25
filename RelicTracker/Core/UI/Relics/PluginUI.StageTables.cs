using ECommons.ExcelServices;
using Genesis;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using System.Numerics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private (string Series, Job Job) shownJob;

    private int DrawJobStageTable(RelicLine line, IReadOnlyList<Job> jobs, int slot, int selected, RelicOwnership ownership)
    {
        var tiers = VisibleTierCount(line);
        var current = Enumerable.Range(0, jobs.Count).Select(row => CurrentStepTier(line, row, ownership)).ToArray();
        var progress = current.Select((tier, row) => tier > 0 && tier < tiers ? StageProgress(line, row, tier) : null).ToArray();
        var status = current.Select((tier, row) => tier >= tiers ? RelicsStrings.StageFinished
            : tier == 0 ? RelicsStrings.JobNotStarted
            : progress[row] is var (value, max) ? $"{GameText.Name(line.StepName(tier))} {value:N0}/{max:N0}"
            : GameText.Name(line.StepName(tier))).ToArray();
        var finished = current.Count(tier => tier >= tiers);
        var summary = Loc.Format(RelicsStrings.AllJobsSummary, finished, jobs.Count, current.Count(tier => tier > 0) - finished);
        bool open;
        using (ImRaii.PushColor(ImGuiCol.Text, MutedColor))
        {
            ImGui.SetNextItemOpen(!config.HideOtherJobs);
            open = ImGui.TreeNodeEx(summary + "###all_jobs", ImGuiTreeNodeFlags.NoTreePushOnOpen | ImGuiTreeNodeFlags.SpanAvailWidth);
        }

        if (open == config.HideOtherJobs)
        {
            config.HideOtherJobs = !open;
            config.OnSettingChanged();
        }

        if (!open)
        {
            shownJob = default;
        }

        var names = jobs.Select(GameText.Job).ToArray();
        Widgets.BlockGrid("##JobStageTable", names.Max(name => ImGui.CalcTextSize(name).X), [.. Enumerable.Range(0, tiers).Select(tier => GameText.Name(line.StepName(tier)))], open ? jobs.Count : 1, (index, height) =>
        {
            var row = open ? index : slot;
            var next = current[row];
            using (ImRaii.PushColor(ImGuiCol.Text, row == slot ? AccentColor : MutedColor))
            using (ImRaii.PushStyle(ImGuiStyleVar.SelectableTextAlign, new Vector2(0f, 0.5f)))
            {
                if (ImGui.Selectable(names[row], false, ImGuiSelectableFlags.None, new(0, height)))
                {
                    SelectJob(line, jobs[row]);
                    selected = Math.Min(next, tiers - 1);
                }
            }

            if (open && row == slot && shownJob != (line.CollectType, jobs[row]))
            {
                shownJob = (line.CollectType, jobs[row]);
                if (!ImGui.IsItemVisible())
                {
                    ImGui.SetScrollHereY();
                }
            }

            Widgets.Tooltip($"{names[row]}: {status[row]}\n{Loc.Format(RelicsStrings.JobOpensCurrentStage, names[row])}");
            for (var tier = 0; tier < tiers; tier++)
            {
                ImGui.TableNextColumn();
                using var id = ImRaii.PushId(tier);
                var done = ownership.IsStepDoneOrManual(line, row, tier);
                var now = !done && tier == next && next > 0;
                var fraction = now && progress[row] is var (value, max) ? (float)value / Math.Max(1, max) : 0f;
                var text = !now ? string.Empty : progress[row] is null ? "●" : $"{(int)(fraction * 100)}%";
                if (Widgets.Block("##block", text, height, now ? AccentColor : null, fraction, row == slot && tier == selected, done))
                {
                    SelectJob(line, jobs[row]);
                    inspectedTier = tier == next ? null : tier;
                    selected = tier;
                }

                Widgets.Tooltip($"{names[row]} - {(now ? status[row] : GameText.Name(line.StepName(tier)))}\n{ItemDisplayNames.Resolve(line.RelicId(row, tier))}");
            }
        }, selectedColumn: selected);
        ImGui.Spacing();
        return selected;
    }

    private (int Value, int Max)? StageProgress(RelicLine line, int slot, int tier)
    {
        if (line.CollectType != ZodiacLine)
        {
            return null;
        }

        var from = line.RelicId(slot, tier - 1);
        return line.StepName(tier) switch
        {
            "Animus" when ZodiacProgress.Groups(from) is { } books => (ZodiacProgress.BooksDone(from), books.Sum()),
            "Novus" when ZodiacProgress.Scroll(NovusOf(line, slot)) is { Held: true } scroll => (scroll.Infused, scroll.Limit),
            "Nexus" when ZodiacProgress.Light(from) is { } light => (light, ZodiacProgress.FullLight),
            "Zeta" when ZodiacProgress.Mahatma(from) is { } mahatma => (mahatma.Complete ? ZodiacProgress.MahatmaCount : mahatma.Mahatma - 1, ZodiacProgress.MahatmaCount),
            _ => null,
        };
    }

    private int DrawArmorGroupTierTable(ArmorSet set, string[] groups, int selected, RelicOwnership ownership)
    {
        var firstGroup = IsJobArmorSet(set) ? RelicsStrings.AllJobs : RelicsStrings.AllRoles;
        string[] labels = [firstGroup, .. groups];
        Widgets.BlockGrid("##ArmorGroupTierTable", labels.Max(label => ImGui.CalcTextSize(label).X), [.. set.Tiers.Select(tier => GameText.Name(tier.Label))], labels.Length, (row, height) =>
        {
            int? group = row == 0 ? null : row - 1;
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ((height - ImGui.GetTextLineHeight()) / 2f));
            var next = FirstIncompleteArmorTier(set, ownership, group);
            ImGui.TextColored(group == armorGroup ? AccentColor : MutedColor, labels[row]);
            for (var tier = 0; tier < set.Tiers.Count; tier++)
            {
                ImGui.TableNextColumn();
                using var id = ImRaii.PushId(tier);
                var (owned, total) = ArmorGroupProgress(set.Tiers[tier], ownership, group);
                if (Widgets.Block("##block", $"{owned}/{total}", height, owned > 0 && tier == next ? AccentColor : null, (float)owned / Math.Max(1, total),
                        group == armorGroup && tier == selected, total > 0 && owned >= total))
                {
                    armorGroup = group;
                    selected = tier;
                }

                Widgets.Tooltip($"{labels[row]} - {GameText.Name(set.Tiers[tier].Label)}");
            }
        }, selectedColumn: selected);
        ImGui.Spacing();
        return selected;
    }
}
