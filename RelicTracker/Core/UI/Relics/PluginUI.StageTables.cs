using ECommons.ExcelServices;
using Genesis;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using System.Numerics;

namespace RelicTracker;

public sealed partial class PluginUI
{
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
        DrawWrapped(MutedColor, Loc.Format(RelicsStrings.AllJobsSummary, finished, jobs.Count, current.Count(tier => tier > 0) - finished));

        DrawBlockTable("##JobStageTable", ImGui.GetFontSize() * 3.5f, [.. Enumerable.Range(0, tiers).Select(tier => GameText.Name(line.StepName(tier)))],
            status.Max(text => ImGui.CalcTextSize(text).X), jobs.Count, (row, height) =>
            {
                var next = current[row];
                var name = GameText.Job(jobs[row]);
                var color = next >= tiers ? GoodColor : next > 0 ? Theme.Colors.Accent.Bright : MutedColor;
                if (row == slot)
                {
                    ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(Theme.Colors.Control));
                }

                using (ImRaii.PushColor(ImGuiCol.Text, row == slot ? Theme.Colors.Accent.Bright : next > 0 ? Theme.Colors.Text : MutedColor))
                using (ImRaii.PushStyle(ImGuiStyleVar.SelectableTextAlign, new Vector2(0f, 0.5f)))
                {
                    if (ImGui.Selectable(name, false, ImGuiSelectableFlags.None, new(0, height)))
                    {
                        SelectJob(line, jobs[row]);
                        selected = Math.Min(next, tiers - 1);
                    }
                }

                Tooltip(Loc.Format(RelicsStrings.JobOpensCurrentStage, name));
                for (var tier = 0; tier < tiers; tier++)
                {
                    ImGui.TableNextColumn();
                    using var id = ImRaii.PushId(tier);
                    var now = tier == next && next > 0;
                    var fraction = now && progress[row] is var (value, max) ? (float)value / Math.Max(1, max) : 0f;
                    var text = ownership.IsStepDoneOrManual(line, row, tier) ? "✓" : !now ? string.Empty : progress[row] is null ? "●" : $"{(int)(fraction * 100)}%";
                    if (DrawBlock(text, text == "✓" ? GoodColor : now ? Theme.Colors.Accent.Main : null, fraction, row == slot && tier == selected, height))
                    {
                        SelectJob(line, jobs[row]);
                        inspectedTier = tier == next ? null : tier;
                        selected = tier;
                    }

                    Tooltip($"{name} - {GameText.Name(line.StepName(tier))}\n{ItemDisplayNames.Resolve(line.RelicId(row, tier))}");
                }

                ImGui.TableNextColumn();
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ((height - ImGui.GetTextLineHeight()) / 2f));
                ImGui.TextColored(color, status[row]);
            });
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
        DrawBlockTable("##ArmorGroupTierTable", ImGui.GetFontSize() * 6f, [.. set.Tiers.Select(tier => GameText.Name(tier.Label))], 0f, groups.Length + 1, (row, height) =>
        {
            int? group = row == 0 ? null : row - 1;
            var label = group is { } index ? groups[index] : IsJobArmorSet(set) ? RelicsStrings.AllJobs : RelicsStrings.AllRoles;
            if (group == armorGroup)
            {
                ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(Theme.Colors.Control));
            }

            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ((height - ImGui.GetTextLineHeight()) / 2f));
            ImGui.TextColored(group == armorGroup ? Theme.Colors.Accent.Bright : Theme.Colors.Text, label);
            for (var tier = 0; tier < set.Tiers.Count; tier++)
            {
                ImGui.TableNextColumn();
                using var id = ImRaii.PushId(tier);
                var (owned, total) = ArmorGroupProgress(set.Tiers[tier], ownership, group);
                var done = total > 0 && owned >= total;
                if (DrawBlock($"{owned}/{total}", done ? GoodColor : owned > 0 ? Theme.Colors.Accent.Main : null, done ? 0f : (float)owned / Math.Max(1, total),
                        group == armorGroup && tier == selected, height))
                {
                    armorGroup = group;
                    selected = tier;
                }

                Tooltip($"{label} - {GameText.Name(set.Tiers[tier].Label)}");
            }
        });
        return selected;
    }

    private static void DrawBlockTable(string name, float firstWidth, IReadOnlyList<string> columns, float lastWidth, int rows, Action<int, float> drawRow)
    {
        var padding = ImGui.GetStyle().CellPadding;
        var rowHeight = ImGui.GetFrameHeight();
        var columnWidth = columns.Select(column => ImGui.CalcTextSize(column).X).Append(ImGui.GetFontSize() * 3f).Max();
        var available = ImGui.GetContentRegionAvail();
        var count = columns.Count + (lastWidth > 0f ? 2 : 1);
        var fitsWidth = firstWidth + lastWidth + (columnWidth * columns.Count) + (padding.X * 2f * count) <= available.X;
        var height = ((rows + 1) * (rowHeight + (padding.Y * 2f))) + (fitsWidth ? 0f : ImGui.GetStyle().ScrollbarSize);
        var limit = available.Y * 0.55f;
        var scrolls = !fitsWidth || height > limit;
        var flags = ImGuiTableFlags.NoSavedSettings | (fitsWidth ? ImGuiTableFlags.None : ImGuiTableFlags.ScrollX | ImGuiTableFlags.SizingFixedFit)
            | (scrolls ? ImGuiTableFlags.ScrollY : ImGuiTableFlags.None);
        using var table = ImRaii.Table($"{name}{fitsWidth}{scrolls}", count, flags, new(0, scrolls ? Math.Min(height, limit) : 0f));
        if (!table)
        {
            return;
        }

        if (scrolls)
        {
            ImGui.TableSetupScrollFreeze(1, 1);
        }

        ImGui.TableSetupColumn("##first", ImGuiTableColumnFlags.WidthFixed, firstWidth);
        foreach (var column in columns)
        {
            ImGui.TableSetupColumn(column, fitsWidth ? ImGuiTableColumnFlags.WidthStretch : ImGuiTableColumnFlags.WidthFixed, fitsWidth ? 1f : columnWidth);
        }

        if (lastWidth > 0f)
        {
            ImGui.TableSetupColumn("##last", ImGuiTableColumnFlags.WidthFixed, lastWidth);
        }

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        foreach (var column in columns)
        {
            ImGui.TableNextColumn();
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0f, (ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(column).X) / 2f));
            ImGui.TextColored(MutedColor, column);
        }

        for (var row = 0; row < rows; row++)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            using var id = ImRaii.PushId(row);
            drawRow(row, rowHeight);
        }
    }

    private static bool DrawBlock(string text, Vector4? color, float fraction, bool selected, float height)
    {
        var clicked = ImGui.InvisibleButton("##block", new(Math.Max(1f, ImGui.GetContentRegionAvail().X), height));
        var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var rounding = ImGui.GetStyle().FrameRounding;
        var drawList = ImGui.GetWindowDrawList();
        var fill = color is { } tint ? tint with { W = 0.18f } : Theme.Colors.Panel;
        drawList.AddRectFilled(min, max, ImGui.GetColorU32(fill), rounding);
        if (fraction > 0f && color is { } full)
        {
            drawList.AddRectFilled(min, max with { X = min.X + ((max.X - min.X) * Math.Min(1f, fraction)) }, ImGui.GetColorU32(full with { W = 0.35f }), rounding);
        }

        if (ImGui.IsItemHovered())
        {
            drawList.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Colors.ControlHover with { W = 0.4f }), rounding);
        }

        if (selected)
        {
            drawList.AddRect(min, max, ImGui.GetColorU32(Theme.Colors.Accent.Bright), rounding);
        }

        drawList.AddText((min + max - ImGui.CalcTextSize(text)) / 2f, ImGui.GetColorU32(color is null ? MutedColor : color == GoodColor ? GoodColor : Theme.Colors.Accent.Bright), text);
        return clicked;
    }
}
