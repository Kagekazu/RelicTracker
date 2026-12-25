namespace RelicTracker.Runner;

public static class RelicStats
{
    // Stats that take the same place on a tank or physical weapon and on a caster's.
    public static readonly uint[][] Groups = [[27], [44], [22], [45, 46], [19, 6]];

    public static int Rank(uint param, IReadOnlyList<uint> picks)
    {
        var group = Array.FindIndex(Groups, stats => stats.Contains(param));
        if (group < 0)
        {
            return int.MaxValue;
        }

        for (var place = 0; place < picks.Count; place++)
        {
            if (Groups[group].Contains(picks[place]))
            {
                return place;
            }
        }

        return picks.Count + group;
    }

    // The game doesn't check that the three differ.
    public static int[]? Choose(IReadOnlyList<uint> options, IReadOnlyList<uint> picks)
    {
        int[] best = [.. Enumerable.Range(0, options.Count).Where(index => Rank(options[index], picks) != int.MaxValue).OrderBy(index => Rank(options[index], picks)).Take(3)];
        return best.Length == 3 && best.Select(index => options[index]).Distinct().Count() == 3 ? best : null;
    }

    public static uint[] Swap(IReadOnlyList<uint> picks, int place, uint stat) =>
        [.. picks.Select((old, index) => index == place ? stat : old == stat ? picks[place] : old)];
}
