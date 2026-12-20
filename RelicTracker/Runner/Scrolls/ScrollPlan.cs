namespace RelicTracker.Runner.Scrolls;

public sealed record ScrollStat(uint Param, IReadOnlyList<uint> Materia, IReadOnlyList<int> Chance, IReadOnlyList<int> Grade)
{
    public int Cap => Chance.Count;
}

public static class ScrollPlan
{
    private const int MaxStats = 5;
    private const double BuyWeight = 1_000;
    private const double SafeChance = 0.98;

    public static int[]? Targets(IReadOnlyList<ScrollStat> stats, IReadOnlyList<int> infused, int limit, Func<uint, bool> allowed, Func<uint, int> held, bool fewestStats)
    {
        Dictionary<(int Used, int Total), (double Cost, int[] Targets)> best = new() { [(0, 0)] = (0, []) };
        for (var index = 0; index < stats.Count; index++)
        {
            var stat = stats[index];
            var from = infused[index];
            var to = allowed(stat.Param) ? Math.Max(from, stat.Cap) : from;
            double[] costs = [.. Enumerable.Range(from, to - from + 1).Select(target => Cost(stat, from, target, held))];
            Dictionary<(int Used, int Total), (double Cost, int[] Targets)> next = [];
            foreach (var ((used, total), (cost, targets)) in best)
            {
                for (var target = from; target <= to && total + target <= limit; target++)
                {
                    var key = (used + (target > 0 ? 1 : 0), total + target);
                    var sum = cost + costs[target - from];
                    if (key.Item1 <= MaxStats && (!next.TryGetValue(key, out var known) || sum < known.Cost))
                    {
                        next[key] = (sum, [.. targets, target]);
                    }
                }
            }

            best = next;
        }

        return best.Where(entry => entry.Key.Total == limit).OrderBy(entry => fewestStats ? entry.Key.Used : 0).ThenBy(entry => entry.Value.Cost).Select(entry => entry.Value.Targets).FirstOrDefault();
    }

    public static bool StillFits(IReadOnlyList<ScrollStat> stats, IReadOnlyList<int> infused, IReadOnlyList<int> targets, int limit, Func<uint, bool> allowed) =>
        targets.Count == stats.Count
        && targets.Sum() == limit
        && targets.Count(target => target > 0) <= MaxStats
        && Enumerable.Range(0, stats.Count).All(index => targets[index] >= infused[index]
            && (targets[index] == infused[index] || (allowed(stats[index].Param) && targets[index] <= stats[index].Cap)));

    public static Dictionary<uint, int> Needs(IReadOnlyList<ScrollStat> stats, IReadOnlyList<int> infused, IReadOnlyList<int> targets)
    {
        Dictionary<uint, int> needs = [];
        for (var index = 0; index < stats.Count; index++)
        {
            foreach (var (materia, expected) in Expected(stats[index], infused[index], targets[index]))
            {
                needs[materia] = RoundUp(expected);
            }
        }

        return needs;
    }

    public static Dictionary<uint, int> SafeNeeds(IReadOnlyList<ScrollStat> stats, IReadOnlyList<int> infused, IReadOnlyList<int> targets) =>
        Enumerable.Range(0, stats.Count)
            .SelectMany(index => Enumerable.Range(infused[index], targets[index] - infused[index])
                .GroupBy(step => stats[index].Materia[stats[index].Grade[step]], step => stats[index].Chance[step] / 100d))
            .ToDictionary(grade => grade.Key, grade => SafeTries([.. grade]));

    private static int SafeTries(double[] chances)
    {
        var reached = new double[chances.Length + 1];
        reached[0] = 1;
        var tries = 0;
        while (reached[^1] < SafeChance)
        {
            tries++;
            for (var step = chances.Length - 1; step >= 0; step--)
            {
                var moved = reached[step] * chances[step];
                reached[step] -= moved;
                reached[step + 1] += moved;
            }
        }

        return tries;
    }

    // The window lists every stat's four grades in this order.
    public static (uint Materia, int Entry)? Next(IReadOnlyList<ScrollStat> stats, IReadOnlyList<int> infused, IReadOnlyList<int> targets, Func<uint, int> held)
    {
        for (var index = 0; index < stats.Count; index++)
        {
            if (infused[index] < targets[index] && stats[index].Grade[infused[index]] is var grade && stats[index].Materia[grade] is var materia && held(materia) > 0)
            {
                return (materia, (index * 4) + grade);
            }
        }

        return null;
    }

    private static double Cost(ScrollStat stat, int from, int target, Func<uint, int> held)
    {
        var expected = Expected(stat, from, target);
        return expected.Sum(entry => entry.Value + (BuyWeight * Math.Max(0, RoundUp(entry.Value) - held(entry.Key))));
    }

    private static Dictionary<uint, double> Expected(ScrollStat stat, int from, int target)
    {
        Dictionary<uint, double> expected = [];
        for (var step = from; step < target; step++)
        {
            var materia = stat.Materia[stat.Grade[step]];
            expected[materia] = expected.GetValueOrDefault(materia) + (100d / stat.Chance[step]);
        }

        return expected;
    }

    private static int RoundUp(double expected) => (int)Math.Ceiling(expected - 1e-6);
}
