namespace RelicTracker.Runner.Occult;

public enum ArmorMoveKind { Swap, BuyPiece, BuyWithGold, BuyWithSilver, Upgrade }

public readonly record struct ArmorMove(ArmorMoveKind Kind, int Slot, int Tier, int Amount = 1);

public readonly record struct ArmorPiece(int Level, bool Blocked = false, int Swap = 0);

public readonly record struct ArmorPurse(int Silver, int Gold, int Fixatives);

public static class ArmorPlan
{
    public const int NoPiece = -1;
    public const int PiecePrice = 4_000;
    public const int SilverPrice = 1_200;
    public const int GoldPrice = 1_920;
    private const int SilverFull = 8_000;
    private const int GoldFull = 7_680;
    private const int FixativeWorth = 10_000;
    private const int PieceWorth = 20_000;
    private static readonly int[] FixativesFor = [0, 3, 4, 8];

    public static bool Complete(IReadOnlyList<ArmorPiece> pieces, int target) => pieces.All(piece => piece.Blocked || piece.Level >= target);

    public static List<ArmorMove> Moves(IReadOnlyList<ArmorPiece> pieces, ArmorPurse purse, int target) => Moves(pieces, purse, target, out _);

    // Obols stop at 9,999, so a full purse is worth a trip even when it doesn't finish the stage.
    public static bool WorthTheTrip(IReadOnlyList<ArmorPiece> pieces, ArmorPurse purse, int target)
    {
        var moves = Moves(pieces, purse, target, out var after);
        return moves.Any(move => move.Kind == ArmorMoveKind.Swap)
               || Stage(after, pieces, target) > Stage([.. pieces.Select(piece => piece.Level)], pieces, target)
               || (purse.Silver >= SilverFull && moves.Any(move => move.Kind is ArmorMoveKind.BuyPiece or ArmorMoveKind.BuyWithSilver))
               || (purse.Gold >= GoldFull && moves.Any(move => move.Kind == ArmorMoveKind.BuyWithGold));
    }

    public static int Worth(IReadOnlyList<ArmorPiece> pieces, ArmorPurse purse) =>
        purse.Silver + purse.Gold + (purse.Fixatives * FixativeWorth)
        + pieces.Where(piece => piece.Level >= 0).Sum(piece => PieceWorth + piece.Level + (FixativesFor.Take(piece.Level + 1).Sum() * FixativeWorth));

    public static bool OnlyUpgradesChanged(IReadOnlyList<uint> saved, IReadOnlyList<uint> worn, IReadOnlySet<int> upgraded)
    {
        int[] changed = [.. Enumerable.Range(0, saved.Count).Where(slot => saved[slot] != worn[slot])];
        return changed.Length > 0 && changed.All(slot => upgraded.Contains(slot) && worn[slot] != 0);
    }

    private static int Stage(int[] levels, IReadOnlyList<ArmorPiece> pieces, int target) =>
        levels.Where((_, slot) => !pieces[slot].Blocked).DefaultIfEmpty(target).Min();

    private static List<ArmorMove> Moves(IReadOnlyList<ArmorPiece> pieces, ArmorPurse purse, int target, out int[] levels)
    {
        List<ArmorMove> moves = [];
        int[] reached = levels = [.. pieces.Select(piece => piece.Level)];
        int[] open = [.. Enumerable.Range(0, pieces.Count).Where(slot => !pieces[slot].Blocked && reached[slot] < target)];
        var (silver, gold, fixatives) = purse;

        foreach (var slot in open.Where(slot => pieces[slot].Swap > Math.Max(reached[slot], 0)))
        {
            moves.Add(new(ArmorMoveKind.Swap, slot, reached[slot] = pieces[slot].Swap));
        }

        foreach (var slot in open.Where(slot => reached[slot] == NoPiece))
        {
            if (silver < PiecePrice)
            {
                break;
            }

            silver -= PiecePrice;
            moves.Add(new(ArmorMoveKind.BuyPiece, slot, reached[slot] = 0));
        }

        var missing = open.Sum(slot => FixativesFor.Skip(Math.Max(reached[slot], 0) + 1).Take(target - Math.Max(reached[slot], 0)).Sum()) - fixatives;
        Buy(ArmorMoveKind.BuyWithGold, gold / GoldPrice);
        if (open.All(slot => reached[slot] >= 0))
        {
            Buy(ArmorMoveKind.BuyWithSilver, silver / SilverPrice);
        }

        for (var tier = 1; tier <= target && open.All(slot => reached[slot] >= tier - 1); tier++)
        {
            foreach (var slot in open.Where(slot => reached[slot] == tier - 1 && fixatives >= FixativesFor[tier]))
            {
                fixatives -= FixativesFor[tier];
                moves.Add(new(ArmorMoveKind.Upgrade, slot, reached[slot] = tier));
            }
        }

        return moves;

        void Buy(ArmorMoveKind kind, int affordable)
        {
            var amount = Math.Min(missing, affordable);
            if (amount > 0)
            {
                missing -= amount;
                fixatives += amount;
                moves.Add(new(kind, NoPiece, NoPiece, amount));
            }
        }
    }
}
