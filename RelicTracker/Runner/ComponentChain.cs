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

    // Each stage weighs more than what went into it, so every buy, craft and trade raises this even at the lowest reward.
    public static int Progress(IReadOnlyList<Tier> tiers, uint final)
    {
        var total = 0;
        var weight = 1;
        foreach (var tier in tiers)
        {
            total += (int)tier.Material * weight;
            weight = (weight * (int)tier.PerCraft) + 1;
            total += (int)tier.Components * weight;
            weight++;
        }

        return total + ((int)final * weight);
    }
}
