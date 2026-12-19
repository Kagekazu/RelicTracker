namespace RelicTracker.Runner;

public enum ChainStep { Done, HandIn, Craft, Buy }

public static class ComponentChain
{
    public readonly record struct Tier(uint Material, uint Components, uint PerCraft);

    public static (ChainStep Step, int Tier, uint Amount) Next(IReadOnlyList<Tier> tiers, uint final, uint need, uint bestReward)
    {
        if (final >= need)
        {
            return (ChainStep.Done, 0, 0);
        }

        if (tiers.Any(tier => tier.Components > 0))
        {
            return (ChainStep.HandIn, 0, 0);
        }

        for (var index = 0; index < tiers.Count; index++)
        {
            if (tiers[index].Material >= tiers[index].PerCraft)
            {
                return (ChainStep.Craft, index, tiers[index].Material / tiers[index].PerCraft);
            }
        }

        return (ChainStep.Buy, 0, (need - final + bestReward - 1) / bestReward);
    }

    public static bool BatchFailed(uint crafts, uint tradable) => tradable == 0 && crafts >= 5;

    public static uint[] CraftsLeft(IReadOnlyList<Tier> tiers, uint final, uint need, uint bestReward)
    {
        var crafts = new uint[tiers.Count];
        var missing = need > final ? need - final : 0;
        for (var index = tiers.Count - 1; index >= 0; index--)
        {
            var components = (missing + bestReward - 1) / bestReward;
            crafts[index] = components > tiers[index].Components ? components - tiers[index].Components : 0;
            var materials = crafts[index] * tiers[index].PerCraft;
            missing = materials > tiers[index].Material ? materials - tiers[index].Material : 0;
        }

        return crafts;
    }

    public static uint MostNeeded(IReadOnlyList<Tier> tiers, uint need) => tiers.Aggregate(need, (total, tier) => total * tier.PerCraft);
}
