using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class ComponentChainTests
{
    // Bags, crafting and trading reduced to counts; `reward` is what each component trades for.
    private static (uint Bought, int Rounds, uint Final) Run(uint reward, uint tradable = 100)
    {
        uint[] materials = new uint[4];
        uint[] components = new uint[3];
        uint[] perCraft = [1, 2, 2];
        uint bought = 0;
        var rounds = 0;
        ComponentChain.Tier[] Tiers() => [.. Enumerable.Range(0, 3).Select(i => new ComponentChain.Tier(materials[i], components[i], perCraft[i]))];
        int? last = null;
        while (rounds < 10_000)
        {
            var now = ComponentChain.Progress(Tiers(), materials[3]);
            if (now <= last)
            {
                break;
            }

            last = now;
            var (step, tier, amount) = ComponentChain.Next(Tiers(), materials[3], 60, 2);
            if (step == ChainStep.Done)
            {
                break;
            }

            rounds++;
            switch (step)
            {
                case ChainStep.Buy:
                    materials[0] += amount;
                    bought += amount;
                    break;
                case ChainStep.Craft:
                    materials[tier] -= amount * perCraft[tier];
                    components[tier] += amount * tradable / 100;
                    break;
                case ChainStep.HandIn:
                    for (var index = 0; index < 3; index++)
                    {
                        materials[index + 1] += components[index] * reward;
                        components[index] = 0;
                    }

                    break;
            }
        }

        return (bought, rounds, materials[3]);
    }

    [Fact]
    public void BestQualityTakesThirtyMaterials()
    {
        Assert.Equal((30u, 7, 60u), Run(reward: 2));
    }

    [Fact]
    public void LowQualityKeepsBuyingUntilTheToolIsCovered()
    {
        var (bought, _, final) = Run(reward: 1);
        Assert.True(final >= 60);
        Assert.InRange(bought, 60u, 260u);
    }

    [Fact]
    public void ComponentsTooPoorToTradeStopTheChain()
    {
        Assert.Equal((30u, 2, 0u), Run(reward: 2, tradable: 0));
    }
}
