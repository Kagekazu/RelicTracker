namespace RelicTracker.Runner;

public enum ChainStep { Done, HandIn, Craft, Buy }

// Resplendent: material A to C are each crafted into a collectable component, which trades for one or two of the next material.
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

        // Later components take as many materials as the best reward gives, so one bought material can make one best reward.
        return (ChainStep.Buy, 0, (need - final + bestReward - 1) / bestReward);
    }

    // A small top-up batch can come out empty by bad luck; a full one means gear or settings are the problem.
    public static bool BatchFailed(uint crafts, uint tradable) => tradable == 0 && crafts >= 5;

    // How many of each component are still to be made when every trade gives the best reward.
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

    // What the first material costs when every trade gives the lowest reward: buying more than this means crafts are failing.
    public static uint MostNeeded(IReadOnlyList<Tier> tiers, uint need) => tiers.Aggregate(need, (total, tier) => total * tier.PerCraft);
}
