using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class ComponentChainTests
{
    // Bags, crafting and trading reduced to counts; `reward` is what each component trades for, every `failEvery`th craft is wasted.
    private static (uint Bought, int Rounds, uint Final) Run(uint reward, uint failEvery = uint.MaxValue)
    {
        uint[] materials = new uint[4];
        uint[] components = new uint[3];
        uint[] perCraft = [1, 2, 2];
        uint bought = 0, crafted = 0;
        var rounds = 0;
        ComponentChain.Tier[] Tiers() => [.. Enumerable.Range(0, 3).Select(i => new ComponentChain.Tier(materials[i], components[i], perCraft[i]))];
        while (rounds < 10_000)
        {
            var (step, tier, amount) = ComponentChain.Next(Tiers(), materials[3], 60, 2);
            if (step == ChainStep.Done || (step == ChainStep.Buy && bought + amount > ComponentChain.MostNeeded(Tiers(), 60)))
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
                    components[tier] += (uint)Enumerable.Range(0, (int)amount).Count(_ => ++crafted % failEvery != 0);
                    if (ComponentChain.BatchFailed(amount, components[tier]))
                    {
                        return (bought, rounds, materials[3]);
                    }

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
        Assert.InRange(bought, 60u, 240u);
    }

    [Fact]
    public void AFewWastedComponentsDontStopTheChain()
    {
        var (bought, _, final) = Run(reward: 2, failEvery: 10);
        Assert.True(final >= 60);
        Assert.InRange(bought, 31u, 60u);
    }

    [Fact]
    public void ComponentsTooPoorToTradeStopTheChain()
    {
        Assert.Equal((30u, 2, 0u), Run(reward: 2, failEvery: 1));
    }

    [Fact]
    public void CraftsLeftCountsWhatIsAlreadyHeld()
    {
        Assert.Equal([30u, 30u, 30u], ComponentChain.CraftsLeft([new(0, 0, 1), new(0, 0, 2), new(0, 0, 2)], 0, 60, 2));
        Assert.Equal([0u, 5u, 25u], ComponentChain.CraftsLeft([new(0, 0, 1), new(10, 0, 2), new(40, 0, 2)], 10, 60, 2));
        Assert.Equal(240u, ComponentChain.MostNeeded([new(0, 0, 1), new(0, 0, 2), new(0, 0, 2)], 60));
    }
}
