namespace RelicTracker.Framework;

public static class ArmorCostCalculator
{
    public const int PiecesPerSet = 5;

    public const string ArcanautsSet = "Arcanaut's";
    public const string PhantomVisionSet = "Phantom Vision";
    public const string BozjanSet = "Bozjan";
    public const string LawsOrderSet = "Law's Order";

    public static uint ArmorPieceCredit(
        ArmorLine line,
        ArmorSet set,
        ArmorTier tier,
        ArmorCostRow cost,
        Func<uint, uint> ownedLookup,
        RelicOwnership? ownership = null)
    {
        var credit = 0u;
        var tierIndex = set.Tiers.IndexOf(tier);
        for (var index = 0; index < tier.Pieces; index++)
        {
            if (PieceSatisfied(line, set, tierIndex, index, ownedLookup)
                || ownership?.IsArmorPieceOwned(tier.CollectType, index) == true)
            {
                credit += cost.SlotPrices[index % PiecesPerSet];
            }
        }

        return credit;
    }

    // Tiers share currencies, so what one tier takes from the bags is gone for the next; `bags` carries that along.
    public static (uint Inventory, uint Remaining) TakeFromBags(uint currency, uint owed, Dictionary<uint, uint> bags, Func<uint, uint> ownedLookup)
    {
        var inventory = bags.TryGetValue(currency, out var left) ? left : ownedLookup(currency);
        var taken = Math.Min(inventory, owed);
        bags[currency] = inventory - taken;
        return (inventory, owed - taken);
    }

    public static void AddOwnedPieceKeys(
        ArmorLine line,
        ArmorSet set,
        int ownedTierIndex,
        int pieceIndex,
        HashSet<string> done)
    {
        for (var tierIndex = 0; tierIndex <= ownedTierIndex && tierIndex < set.Tiers.Count; tierIndex++)
        {
            done.Add(ProgressKeys.ArmorPiece(set.Tiers[tierIndex].CollectType, pieceIndex));
        }

        if (string.Equals(set.Name, PhantomVisionSet, StringComparison.OrdinalIgnoreCase))
        {
            MarkAllTiers(FindSet(line, ArcanautsSet), pieceIndex, done);
            return;
        }

        if (string.Equals(set.Name, LawsOrderSet, StringComparison.OrdinalIgnoreCase)
            && IsAugmentedTier(set, ownedTierIndex))
        {
            MarkAllTiers(FindSet(line, BozjanSet), pieceIndex, done);
        }
    }

    public static bool PieceSatisfied(
        ArmorLine line,
        ArmorSet costSet,
        int costTierIndex,
        int pieceIndex,
        Func<uint, uint> ownedLookup)
    {
        if (OwnedAtOrAbove(costSet, costTierIndex, pieceIndex, ownedLookup))
        {
            return true;
        }

        if (string.Equals(costSet.Name, ArcanautsSet, StringComparison.OrdinalIgnoreCase))
        {
            var vision = FindSet(line, PhantomVisionSet);
            return vision is not null
                   && OwnedAtOrAbove(vision, minTierIndex: 0, pieceIndex, ownedLookup);
        }

        // Dodokkuli's shop trades an Arcanaut's +1 or +2 piece straight for the same Phantom Vision piece.
        if (string.Equals(costSet.Name, PhantomVisionSet, StringComparison.OrdinalIgnoreCase))
        {
            return costTierIndex is >= 0 and <= 2 && FindSet(line, ArcanautsSet) is { } arcanauts
                && OwnedAtOrAbove(arcanauts, Math.Max(costTierIndex, 1), pieceIndex, ownedLookup);
        }

        if (string.Equals(costSet.Name, BozjanSet, StringComparison.OrdinalIgnoreCase))
        {
            var lawsOrder = FindSet(line, LawsOrderSet);
            if (lawsOrder is null)
            {
                return false;
            }

            var augTier = FindAugmentedTierIndex(lawsOrder);
            return augTier >= 0
                   && OwnedAtOrAbove(lawsOrder, augTier, pieceIndex, ownedLookup);
        }

        return false;
    }

    private static void MarkAllTiers(ArmorSet? set, int pieceIndex, HashSet<string> done)
    {
        if (set is null)
        {
            return;
        }

        for (var tierIndex = 0; tierIndex < set.Tiers.Count; tierIndex++)
        {
            done.Add(ProgressKeys.ArmorPiece(set.Tiers[tierIndex].CollectType, pieceIndex));
        }
    }

    private static bool IsAugmentedTier(ArmorSet set, int tierIndex) =>
        tierIndex >= 0
        && tierIndex < set.Tiers.Count
        && string.Equals(set.Tiers[tierIndex].Label, "Augmented", StringComparison.OrdinalIgnoreCase);

    private static int FindAugmentedTierIndex(ArmorSet set)
    {
        for (var i = 0; i < set.Tiers.Count; i++)
        {
            if (IsAugmentedTier(set, i))
            {
                return i;
            }
        }

        return -1;
    }

    private static ArmorSet? FindSet(ArmorLine line, string setName)
    {
        foreach (var set in line.Sets)
        {
            if (string.Equals(set.Name, setName, StringComparison.OrdinalIgnoreCase))
            {
                return set;
            }
        }

        return null;
    }

    private static bool OwnedAtOrAbove(
        ArmorSet set,
        int minTierIndex,
        int pieceIndex,
        Func<uint, uint> ownedLookup)
    {
        if (minTierIndex < 0)
        {
            return false;
        }

        for (var tierIndex = minTierIndex; tierIndex < set.Tiers.Count; tierIndex++)
        {
            var tier = set.Tiers[tierIndex];
            if (pieceIndex < 0 || pieceIndex >= tier.PieceIds.Count)
            {
                continue;
            }

            var pieceId = tier.PieceIds[pieceIndex];
            if (pieceId != 0 && ownedLookup(pieceId) > 0)
            {
                return true;
            }
        }

        return false;
    }
}
