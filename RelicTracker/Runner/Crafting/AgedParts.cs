namespace RelicTracker.Runner.Crafting;

public static class AgedParts
{
    public const int Price = 3_000;
    private const int TriesPerPart = 3;
    private const int MaxTriesPerRound = 10;

    // Part, the item desynthesized for it.
    public static readonly IReadOnlyDictionary<uint, uint> Sources = new Dictionary<uint, uint>
    {
        [9522] = 9530, // Aged Eye of Fire, Aged Ring
        [9523] = 9531, // Aged Spear Shaft, Aged Spear
        [9524] = 9532, // Aged Mortar Pieces, Aged Mortar
        [9525] = 9533, // Aged Pestle Pieces, Aged Pestle
        [9526] = 9534, // Aged Vellum, Aged Grimoire
        [9527] = 9535, // Dried Ether, Aged Phial
        [9528] = 9536, // Vintage Cooking Sherry, Aged Decanter
        [9529] = 9537, // Stained Cloth, Aged Robe
    };

    // Few at a time: a part can come on the first try, and the rest would be wasted gil.
    public static Dictionary<uint, int> Purchases(IReadOnlyList<(uint Aged, int PartsMissing)> wanted, int gilLeft)
    {
        Dictionary<uint, int> buy = [];
        var left = gilLeft / Price;
        static bool Wants((uint Aged, int PartsMissing) entry, int round) => round < Math.Min(entry.PartsMissing * TriesPerPart, MaxTriesPerRound);
        for (var round = 0; left > 0 && wanted.Any(entry => Wants(entry, round)); round++)
        {
            var current = round;
            foreach (var (aged, _) in wanted.Where(entry => Wants(entry, current)))
            {
                if (left-- <= 0)
                {
                    break;
                }

                buy[aged] = buy.GetValueOrDefault(aged) + 1;
            }
        }

        return buy;
    }
}
