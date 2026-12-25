namespace RelicTracker.Runner;

public sealed record GrowthStat(uint Param, int Target, int Base, int Max);

public sealed record GrowthState(bool Ready, bool Shield, int Sand, int Umbrite, int Treated, IReadOnlyList<GrowthStat> Weapon, int WeaponCap, IReadOnlyList<GrowthStat> Offhand, int OffhandCap)
{
    public int Allocated => Weapon.Sum(stat => stat.Base) + Offhand.Sum(stat => stat.Base);

    public int Cap => WeaponCap + OffhandCap;
}

public enum GrowthMove { Wait, Treat = 2, Allocate = 3, Set = 4, Tab = 5, Close, Short }

public static class GrowthPlan
{
    public const int Half = 90;

    public static (GrowthMove Move, int Index, int Value) Next(GrowthState state, IReadOnlyList<uint> picks, int goal)
    {
        if (!state.Ready)
        {
            return (GrowthMove.Wait, 0, 0);
        }

        if (state.Allocated >= goal)
        {
            return (GrowthMove.Close, 0, 0);
        }

        // The window makes no more treated sand than it takes to reach the half until that is allocated.
        if (state.Allocated + state.Treated < goal && state is { Sand: > 0, Umbrite: > 0 })
        {
            return (GrowthMove.Treat, 0, 0);
        }

        if (state.Treated == 0)
        {
            return (GrowthMove.Short, 0, 0);
        }

        if (Change(state, picks) is not { } change)
        {
            return (GrowthMove.Allocate, 0, 0);
        }

        return change.Shield == state.Shield ? (GrowthMove.Set, change.Index, change.Value) : (GrowthMove.Tab, change.Shield ? 1 : 0, 0);
    }

    public static bool IsSet(GrowthState state, IReadOnlyList<uint> picks) => state.Treated > 0 && Change(state, picks) is null;

    private static (bool Shield, int Index, int Value)? Change(GrowthState state, IReadOnlyList<uint> picks)
    {
        var points = state.Treated;
        var changes = Wanted(state.Weapon, state.WeaponCap, picks, ref points).Select((value, index) => (Shield: false, Index: index, Value: value, state.Weapon[index].Target))
            .Concat(Wanted(state.Offhand, state.OffhandCap, picks, ref points).Select((value, index) => (Shield: true, Index: index, Value: value, state.Offhand[index].Target)))
            .Where(change => change.Value != change.Target)
            .OrderBy(change => change.Value > change.Target)
            .ToList();
        return changes.Count == 0 ? null : (changes[0].Shield, changes[0].Index, changes[0].Value);
    }

    private static int[] Wanted(IReadOnlyList<GrowthStat> stats, int cap, IReadOnlyList<uint> picks, ref int points)
    {
        int[] wanted = [.. stats.Select(stat => stat.Base)];
        var room = cap - wanted.Sum();
        foreach (var index in Enumerable.Range(0, stats.Count).OrderBy(index => RelicStats.Rank(stats[index].Param, picks)))
        {
            var add = Math.Max(0, Math.Min(Math.Min(points, room), stats[index].Max - stats[index].Base));
            wanted[index] += add;
            points -= add;
            room -= add;
        }

        return wanted;
    }
}
