namespace RelicTracker.Runner;

public static class ZodiacOverlap
{
    public sealed record Quest(uint Id, uint Reward, uint[] FirstItems, (byte Sequence, uint[] Dungeons)[] Stops);

    public const byte HandedIn = byte.MaxValue;
    private const uint BombardCore = 9539, SpringWater = 9540, LakeCrystal = 9538, AllaganResin = 9542, BrassKettle = 9544;
    private const uint PerfectMortar = 9512, PerfectPestle = 9513, PerfectVellum = 9514, PerfectPounce = 9515;
    private const uint Flesh = 357, Labor = 358, Method = 359, Mother = 360;

    public static readonly Quest[] Quests =
    [
        new(Flesh, 9506, [BombardCore, SpringWater, LakeCrystal], [(2, [13, 20]), (4, [21, 27])]),
        new(Labor, 9507, [AllaganResin], [(2, [5, 19]), (4, [22, 28])]),
        new(Method, 9508, [], [(1, [10]), (3, [18]), (5, [23]), (7, [26])]),
        new(Mother, 9509, [BombardCore, SpringWater, BrassKettle], [(3, [14, 17, 24]), (5, [25])]),
    ];

    // 0 Fire, 1 Fall, 2 Wind, 3 Earth; in another order a dungeon comes up before its quest can use it.
    private static readonly int[] BookOrder = [1, 3, 2, 1, 0, 0, 2, 0, 1];

    public static int NextCategory(IReadOnlyList<int> books, IReadOnlyList<int> done)
    {
        var seen = new int[books.Count];
        foreach (var category in BookOrder.Where(category => category < books.Count))
        {
            if (++seen[category] > done[category] && seen[category] <= books[category])
            {
                return category;
            }
        }

        return Enumerable.Range(0, books.Count).FirstOrDefault(category => done[category] < books[category], -1);
    }

    // A Paladin's shield books are the last Fire and Fall book of that order, Fire first.
    public static (int Weapon, int Category) NextBook(IReadOnlyList<(int[] Books, int[] Done)> weapons, bool withQuests)
    {
        for (var weapon = 0; weapon < weapons.Count; weapon++)
        {
            var (books, done) = weapons[weapon];
            var category = withQuests && weapon == 0 ? NextCategory(books, done)
                : Enumerable.Range(0, books.Length).FirstOrDefault(index => done[index] < books[index], -1);
            if (category >= 0)
            {
                return (weapon, category);
            }
        }

        return (-1, -1);
    }

    public static (Quest Quest, byte Sequence)? StopFor(uint dungeon, Func<uint, byte> sequence, IReadOnlySet<uint> runBefore)
    {
        foreach (var quest in Quests)
        {
            if (quest.Stops.FirstOrDefault(stop => stop.Dungeons.Contains(dungeon)) is not { Dungeons: not null } stop)
            {
                continue;
            }

            var now = sequence(quest.Id);
            return now >= stop.Sequence || quest.Stops.Any(earlier => earlier.Sequence >= now && earlier.Sequence < stop.Sequence && !earlier.Dungeons.All(runBefore.Contains))
                ? null : (quest, stop.Sequence);
        }

        return null;
    }

    // The quest takes the items within the same round, so bags alone would buy them twice.
    public static bool NeedsFirstItem(int held, byte sequence) => held == 0 && sequence <= 1;

    public static uint Delivered(uint item, Func<uint, byte> sequence)
    {
        uint Past(uint quest, byte step) => sequence(quest) > step ? 1u : 0u;
        return item switch
        {
            BombardCore or SpringWater => Past(Flesh, 1) + Past(Mother, 1),
            LakeCrystal => Past(Flesh, 1),
            BrassKettle => Past(Mother, 1),
            AllaganResin => Past(Labor, 1),
            PerfectMortar or PerfectPestle => Past(Labor, 6),
            PerfectVellum or PerfectPounce => Past(Method, 9),
            _ => 0,
        };
    }
}
