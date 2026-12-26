using RelicTracker.Framework;

namespace RelicTracker.Runner.Collectables;

public static class CollectableValue
{
    public static uint Of(ComponentSource source, Func<int, uint> countAtLeast)
    {
        var total = 0u;
        var reward = 0;
        foreach (var tier in source.Lower.Append(new(source.MinCollectability, source.PerCollectable)))
        {
            total += countAtLeast(tier.MinCollectability) * (uint)(tier.Count - reward);
            reward = tier.Count;
        }

        return total;
    }

    public static (uint Need, uint Held, uint Credit) Toward(int components, int perCollectable, uint owned, uint value)
    {
        var per = (uint)perCollectable;
        var need = ((uint)components + per - 1) / per;
        var covered = owned + value >= components ? need : (owned + value) / per;
        var credit = Math.Min(need, owned / per);
        return (need, covered - Math.Min(covered, credit), credit);
    }
}
