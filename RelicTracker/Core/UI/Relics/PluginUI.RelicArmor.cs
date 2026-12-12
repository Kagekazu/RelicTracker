using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private static string[] ArmorRoleLabels =>
        [RelicsStrings.Fending, RelicsStrings.Maiming, RelicsStrings.Striking, RelicsStrings.Aiming, RelicsStrings.Scouting, RelicsStrings.Healing, RelicsStrings.Casting];

    private void DrawRelicArmorStatusChips(ArmorLine armor, RelicOwnership ownership)
    {
        ImGui.Spacing();
        if (!ArmorAutoTracked)
        {
            DrawStatusChip(RelicsStrings.SavedProgress, StatusChipKind.Muted);
            ImGui.SameLine();
            ImGui.TextWrapped(RelicsStrings.EnableMogVaultOrLinkFfxivCollectInSetupToUpdateYourProgress);
        }
    }

    private (ArmorLine Line, ulong Character)? armorSelection;
    private int armorSetIndex;

    // Set by a right-click on an armour piece: open its set, tier and role instead of the defaults.
    private (string Set, int Tier, int Piece)? pendingArmorFocus;
    private int? inspectedArmorTier;

    private string ArmorPieceCostLabel(ArmorLine line, ArmorTier tier, int pieceIndex)
    {
        if (!data.ArmorCosts.TryGetValue(line.Expansion, out var costs))
        {
            return string.Empty;
        }

        List<string> labels = [];
        foreach (var cost in costs)
        {
            uint quantity = cost.SlotPrices[pieceIndex % ArmorCostCalculator.PiecesPerSet];
            if (cost.CollectType == tier.CollectType && quantity > 0)
            {
                labels.Add($"{quantity:N0} {ItemDisplayNames.Resolve(cost.CurrencyId, cost.Currency)}");
            }
        }

        return string.Join(" · ", labels);
    }
}
