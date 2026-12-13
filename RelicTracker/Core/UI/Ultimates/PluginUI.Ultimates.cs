using Dalamud.Interface.Textures;
using Lumina.Excel.Sheets;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Ultimates;
using System.Numerics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private string[]? ultimateJobRows;

    private void DrawUltimatesTab()
    {
        if (DrawCatalogLoadError())
        {
            return;
        }

        RefreshCollectIfStale();
        var ownership = GetOwnership();
        var lines = catalog.UltimateLines;
        if (lines.Count == 0)
        {
            ImGui.TextColored(MutedColor, UltimatesStrings.NoUltimateWeaponsAvailable);
            return;
        }

        var owned = new int[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            for (int slot = 0; slot < lines[i].Jobs; slot++)
            {
                if (ownership.IsStepDone(lines[i], slot, 0))
                {
                    owned[i]++;
                }
            }
        }

        int total = lines.Sum(line => line.Jobs);
        ImGui.TextColored(HeaderColor, UltimatesStrings.UltimateWeapons);
        ImGui.SameLine();
        ImGui.TextColored(owned.Sum() == total ? GoodColor : MutedColor, Loc.Format(UltimatesStrings.OwnedTotal, owned.Sum(), total));

        bool inventoryLinked = MogVaultIpc.IsReady;
        if (inventoryLinked || CollectActive)
        {
            DrawProgressSourceChip(inventoryLinked, CollectActive);
        }
        else
        {
            DrawStatusChip(UltimatesStrings.SavedProgress, StatusChipKind.Muted);
        }

        if (!inventoryLinked)
        {
            ImGui.TextWrapped(UltimatesStrings.MogVaultIsOffShowingSavedProgress);
        }

        EndStickyHeader();

        ultimateJobRows ??= UltimateJobRows(lines);
        float iconSize = ImGui.GetTextLineHeightWithSpacing() * 1.6f;
        using var table = ImRaii.Table(
            "UltimatesGrid",
            1 + lines.Count,
            ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.BordersOuterH | ImGuiTableFlags.RowBg
            | ImGuiTableFlags.ScrollX | ImGuiTableFlags.ScrollY,
            new(0, -1));
        if (!table)
        {
            return;
        }

        ImGui.TableSetupColumn(UltimatesStrings.Job, ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("WWWW").X);
        foreach (var line in lines)
        {
            ImGui.TableSetupColumn(line.ShortName, ImGuiTableColumnFlags.WidthFixed, Math.Max(iconSize, ImGui.CalcTextSize("00/00").X));
        }

        ImGui.TableSetupScrollFreeze(1, 1);
        ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
        ImGui.TableNextColumn();
        for (int i = 0; i < lines.Count; i++)
        {
            ImGui.TableNextColumn();
            ImGui.TextColored(HeaderColor, lines[i].ShortName);
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(GameText.Duty(lines[i].CollectType));
            }

            ImGui.TextColored(owned[i] == lines[i].Jobs ? GoodColor : MutedColor, $"{owned[i]}/{lines[i].Jobs}");
        }

        var items = GameText.Sheet<Item>();
        foreach (var job in ultimateJobRows)
        {
            ImGui.TableNextRow(ImGuiTableRowFlags.None, iconSize);
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(GameText.Job(job));
            foreach (var line in lines)
            {
                ImGui.TableNextColumn();
                int slot = line.JobList.IndexOf(job);
                uint itemId = slot >= 0 ? line.RelicId(slot, 0) : 0;
                if (itemId == 0 || !items.TryGetRow(itemId, out var item))
                {
                    continue;
                }

                bool has = ownership.IsStepDone(line, slot, 0);
                DrawSeriesIcon(itemId, iconSize, has ? 1f : NotOwnedAlpha);

                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip(Loc.Format(UltimatesStrings.ItemOwnership, item.Name, has ? UltimatesStrings.Owned : UltimatesStrings.NotOwned));
                }
            }
        }
    }

    private const float NotOwnedAlpha = 0.25f;

    private static string[] UltimateJobRows(IReadOnlyList<RelicLine> lines)
    {
        Dictionary<string, int> priority = new(StringComparer.Ordinal);
        foreach (var job in GameSheets.English<ClassJob>())
        {
            priority.TryAdd(job.Abbreviation.ToString(), job.UIPriority);
        }

        return
        [
            .. lines.SelectMany(line => line.JobList)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(job => priority.GetValueOrDefault(job, int.MaxValue))
        ];
    }
}
