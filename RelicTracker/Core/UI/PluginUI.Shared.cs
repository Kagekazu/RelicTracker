using Dalamud.Interface.Utility;
using Genesis;
using RelicTracker.IPC;
using RelicTracker.Resources.Shared;
using System.Numerics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private enum StatusChipKind
    {
        Ok,
        Warn,
        Muted,
    }

    private static readonly TimeSpan CollectRefreshInterval = TimeSpan.FromMinutes(10);

    private bool CollectIdLinked => config.CollectCharacterId != 0;

    private static string Sentence(string text) =>
        text.Length == 0 ? text : string.Concat(char.ToUpperInvariant(text[0]).ToString(), text[1..]);

    private static string WithoutLabel(string line) =>
        line.IndexOfAny([':', '：']) is var colon and > 0 and < 25 ? line[(colon + 1)..].TrimStart() : line;

    private bool CollectActive => CollectIdLinked && ffxivCollect.Snapshot.CharacterId == config.CollectCharacterId;

    private bool ArmorAutoTracked => CollectActive || MogVaultIpc.IsReady;

    private void DrawMogVaultBlocker()
    {
        using var card = Widgets.Card(SharedStrings.MogVaultIsRequired);
        if (!MogVaultIpc.IsInstalled)
        {
            ImGui.TextWrapped(SharedStrings.MaterialsPageUsesMogVault);
            ImGui.TextColored(WarningColor, SharedStrings.InstallMogVaultFromXlplugins);
        }
        else if (!MogVaultIpc.IsEnabled)
        {
            ImGui.TextWrapped(SharedStrings.MogVaultInstalledButDisabled);
            ImGui.TextColored(WarningColor, SharedStrings.EnableMogVaultInXlplugins);
        }
        else
        {
            ImGui.TextWrapped(SharedStrings.MogVaultInstalledButNotReady);
            ImGui.TextColored(WarningColor, SharedStrings.WaitForMogVaultLoading);
        }

        ImGui.Spacing();
        ImGui.TextColored(MutedColor, SharedStrings.MaterialsListAppearsWhenMogVaultReady);
    }

    private void RefreshCollectIfStale() =>
        ffxivCollect.RefreshIfStale(config.CollectCharacterId, CollectRefreshInterval);

    private bool DrawCatalogLoadError()
    {
        if (catalog.Lines.Count > 0)
        {
            return false;
        }

        ImGui.TextColored(WarningColor, SharedStrings.RelicDataFailedToLoad);
        return true;
    }

    private static void Tooltip(string text, ImGuiHoveredFlags flags = ImGuiHoveredFlags.None)
    {
        if (ImGui.IsItemHovered(flags))
        {
            ImGui.SetTooltip(text);
        }
    }

    private void EndStickyHeader()
    {
        ImGui.Dummy(new Vector2(0, 2));
        ImGui.Separator();
        ImGui.Dummy(new Vector2(0, 6));
    }

    private static void NextButton(string label) =>
        WrapSameLine(true, ImGui.CalcTextSize(label).X + (ImGui.GetStyle().FramePadding.X * 2f), ImGui.GetCursorScreenPos().X + Widgets.Available);

    private static void DrawListPane(string id, Action draw)
    {
        var width = Math.Min(ImGui.GetFontSize() * 17f, ImGui.GetContentRegionAvail().X * 0.38f);
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Colors.Track with { W = Theme.Colors.Track.W * 0.5f }))
        using (var list = ImRaii.Child(id, new(width, -1), true))
        {
            if (list)
            {
                draw();
            }
        }

        ImGui.SameLine();
    }

    private static bool DrawListEntry(uint itemId, string title, string? sub, string count, Vector4 countColor, bool selected, float? progress = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var padding = 8f * scale;
        var icon = 28f * scale;
        var start = ImGui.GetCursorPos();
        var left = start.X + padding + icon + padding;
        var end = start.X + ImGui.GetContentRegionAvail().X - padding;
        var right = end - ImGui.CalcTextSize(count).X;
        var titleWidth = Math.Max(icon, right - padding - left);
        var titleHeight = ImGui.CalcTextSize(title, false, titleWidth).Y;
        var subHeight = sub is null ? 0f : ImGui.CalcTextSize(sub, false, end - left).Y;
        var content = Math.Max(icon, titleHeight + subHeight);
        var clicked = Widgets.ListRow("##Open", content + (padding * 2f) + (progress is null ? 0f : 4f * scale), selected);
        var after = ImGui.GetCursorPos();

        ImGui.SetCursorPos(start + new Vector2(padding));
        DrawSeriesIcon(itemId, icon);
        ImGui.SetCursorPos(new Vector2(left, start.Y + padding + (sub is null ? (content - titleHeight) / 2f : 0f)));
        ImGui.PushTextWrapPos(left + titleWidth);
        ImGui.TextUnformatted(title);
        ImGui.PopTextWrapPos();
        if (sub is not null)
        {
            ImGui.SetCursorPos(new Vector2(left, start.Y + padding + titleHeight));
            ImGui.PushTextWrapPos(end);
            ImGui.TextColored(MutedColor, sub);
            ImGui.PopTextWrapPos();
        }

        ImGui.SetCursorPos(new Vector2(right, start.Y + padding + (sub is null ? (content - ImGui.GetTextLineHeight()) / 2f : 0f)));
        ImGui.TextColored(countColor, count);
        if (progress is { } fraction)
        {
            ImGui.SetCursorPos(new Vector2(start.X + padding, start.Y + padding + content + (padding / 2f)));
            Widgets.Bar(fraction, end - start.X - padding, fraction >= 1f ? GoodColor : ProgressColor);
        }

        ImGui.SetCursorPos(after);
        return clicked;
    }

    private static void DrawItemRow(uint itemId, string name, string state, bool ready, string details, Action? extra = null)
    {
        var icon = ImGui.GetFrameHeight() * 1.3f;
        var spacing = ImGui.GetStyle().ItemSpacing;
        var start = ImGui.GetCursorPos();
        var chipLeft = start.X + Widgets.Available - Widgets.ChipWidth(state);
        DrawSeriesIcon(itemId, icon);
        ImGui.SetCursorPos(start with { X = chipLeft });
        Widgets.Chip(state, ready ? GoodColor : ShortColor);
        ImGui.SetCursorPos(start with { X = start.X + icon + spacing.X });
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(chipLeft - spacing.X);
        ImGui.TextUnformatted(name);
        Tooltip(SharedStrings.ClickToCopyName);
        if (ImGui.IsItemClicked())
        {
            var shown = name.Replace(ShoppingListBuilder.HqMark, string.Empty);
            // The market board only finds names in the game's language, which can differ from the plugin's.
            ImGui.SetClipboardText(shown == ItemDisplayNames.Resolve(itemId) ? SheetText<Lumina.Excel.Sheets.Item>(itemId, row => row.Name) : shown);
        }

        if (details.Length > 0)
        {
            DrawWrapped(MutedColor, details);
        }

        ImGui.PopTextWrapPos();
        extra?.Invoke();
        ImGui.EndGroup();
        ImGui.SetCursorPos(start with { Y = Math.Max(ImGui.GetCursorPosY(), start.Y + icon + spacing.Y) });
        ImGui.Dummy(Vector2.Zero);
    }

    private static void DrawStatusChip(string label, StatusChipKind kind) => Widgets.Chip(label, kind switch
    {
        StatusChipKind.Ok => GoodColor,
        StatusChipKind.Warn => WarningColor,
        _ => MutedColor,
    });

    private void TriggerProgressRecheck()
    {
        var collectLinked = config.CollectCharacterId != 0;
        if (!collectLinked && !MogVaultIpc.IsReady)
        {
            return;
        }

        InvalidateOwnershipCache();

        if (collectLinked)
        {
            ffxivCollect.ForceRefresh(config.CollectCharacterId);
        }
    }

    private void DrawProgressSourceChip(bool inventoryLinked, bool collectLinked)
    {
        var label = inventoryLinked && collectLinked
            ? SharedStrings.MogVaultPlusCollect
            : inventoryLinked
                ? SharedStrings.MogVault
                : SharedStrings.FfxivCollect;
        DrawStatusChip(label, StatusChipKind.Ok);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(inventoryLinked && collectLinked ? SharedStrings.ProgressFromMogVaultAndCollect : inventoryLinked ? SharedStrings.ProgressFromMogVault : SharedStrings.ProgressFromFfxivCollect);
        }
    }

    private void DrawQuestRewardsSection(
        string configKey,
        IReadOnlyList<ShoppingQuestRewardRow> rewards,
        string header,
        string blurb,
        ImGuiTableFlags tableFlags,
        float ownedColumnWidth,
        bool showResolvedTooltip)
    {
        if (rewards.Count == 0)
        {
            return;
        }

        var ownedCount = rewards.Count(row => row.Owned > 0);
        if (!DrawCollapsingSection(configKey, header, ownedCount > 0))
        {
            return;
        }

        ImGui.TextColored(MutedColor, blurb);
        ImGui.Spacing();

        using var table = ImRaii.Table($"QuestRewards_{configKey}", 2, tableFlags, new(0, 0));
        if (!table)
        {
            return;
        }

        ImGui.TableSetupColumn(SharedStrings.Reward, ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn(SharedStrings.Owned, ImGuiTableColumnFlags.WidthFixed, ownedColumnWidth);
        ImGui.TableHeadersRow();

        foreach (var reward in rewards)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            if (reward.Resolved)
            {
                ImGui.TextUnformatted(reward.DisplayMaterial);
                if (showResolvedTooltip && ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip(SharedStrings.CountsTowardComponentMaterials);
                }
            }
            else
            {
                ImGui.TextColored(WarningColor, reward.DisplayMaterial);
            }

            ImGui.TableNextColumn();
            ImGui.TextColored(
                reward.Owned > 0 ? GoodColor : MutedColor,
                reward.Resolved ? reward.Owned.ToString() : "-");
        }

        ImGui.Spacing();
    }

    private sealed record StatusMessage(string Text, bool IsError);

    private void DrawStatusMessage(ref StatusMessage? message, string id)
    {
        if (message is null)
        {
            return;
        }

        var shown = message;
        if (ImGui.SmallButton($"x##{id}"))
        {
            message = null;
        }

        ImGui.SameLine();
        DrawWrapped(shown.IsError ? BadColor : GoodColor, shown.Text);
    }

    private uint PrimaryItemId(ShoppingMaterialRow row) =>
        row.ItemId != 0 ? row.ItemId : data.MaterialIdsByName.TryGetValue(row.Material, out var ids) && ids.Count > 0 ? ids[0] : 0;
    private static readonly Vector4 TipColor = new(0.55f, 0.8f, 0.95f, 1f);

    private void DrawNote(string note)
    {
        const float listIndent = 8f;
        ImGui.PushTextWrapPos(0f);
        foreach (var raw in note.Replace("\r", string.Empty).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                ImGui.Spacing();
                continue;
            }

            if (TrySplitListMarker(line, out var marker, out var rest))
            {
                ImGui.Indent(listIndent);
                ImGui.TextColored(MutedColor, marker);
                ImGui.SameLine();
                ImGui.TextUnformatted(rest);
                ImGui.Unindent(listIndent);
            }
            else if (line.StartsWith("Tip:", StringComparison.Ordinal))
            {
                ImGui.TextColored(TipColor, SharedStrings.Tip + line[4..]);
            }
            else if ((line.EndsWith(':') || line.EndsWith('：')) && line.Length <= 40)
            {
                ImGui.Spacing();
                ImGui.TextColored(HeaderColor, line);
            }
            else
            {
                ImGui.TextUnformatted(line);
            }
        }

        ImGui.PopTextWrapPos();
    }

    private static bool TrySplitListMarker(string line, out string marker, out string rest)
    {
        marker = rest = string.Empty;
        if (line.StartsWith("- ", StringComparison.Ordinal))
        {
            marker = "•";
            rest = line[2..];
            return true;
        }

        var dot = line.IndexOf(". ", StringComparison.Ordinal);
        if (dot is > 0 and <= 2 && line[..dot].All(char.IsDigit))
        {
            marker = line[..(dot + 1)];
            rest = line[(dot + 2)..];
            return true;
        }

        return false;
    }

    private void DrawTitleBarVersion(int customTitleBarButtonCount, bool showAdditionalOptionsButton)
    {
        var windowPos = ImGui.GetWindowPos();
        var windowSize = ImGui.GetWindowSize();
        if (windowSize.X <= 0f || windowSize.Y <= 0f)
        {
            return;
        }

        var text = _versionLabel ??= "v" + FormatVersion(Svc.PluginInterface.Manifest.AssemblyVersion);
        var textSize = ImGui.CalcTextSize(text);
        var style = ImGui.GetStyle();
        var buttonSize = ImGui.GetFontSize();
        var spacing = style.ItemInnerSpacing.X;

        var numNativeButtons = 1;
        if (style.WindowMenuButtonPosition == ImGuiDir.Right)
        {
            numNativeButtons++;
        }

        var numCustomButtons = customTitleBarButtonCount + (showAdditionalOptionsButton ? 1 : 0);
        var padRight = (numNativeButtons + numCustomButtons) * (buttonSize + spacing);

        Vector2 position = new(
            windowPos.X + windowSize.X - padRight - textSize.X,
            windowPos.Y + style.FramePadding.Y);

        var color = ImGui.ColorConvertFloat4ToU32(style.Colors[(int)ImGuiCol.TextDisabled]);
        var drawList = ImGui.GetWindowDrawList();
        drawList.PushClipRect(windowPos, windowPos + windowSize, false);
        drawList.AddText(ImGui.GetFont(), ImGui.GetFontSize(), position, color, text);
        drawList.PopClipRect();
    }

    private static string? _versionLabel;

    private static string FormatVersion(Version version) =>
        version.Revision >= 0 ? version.ToString(4) : version.ToString(3);

}
