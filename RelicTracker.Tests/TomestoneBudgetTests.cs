using RelicTracker.Framework;
using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class TomestoneBudgetTests
{
    private long now;

    [Theory]
    [InlineData(60, 75, 150)]
    [InlineData(40, 150, 100)]
    [InlineData(3, 500, 80)]
    public void FarmsAndBuysUntilEverythingIsBoughtWithoutWastingTomestones(uint missing, uint cost, uint reward)
    {
        uint held = 0, runs = 0;
        var expected = TomestoneBudget.RunsLeft(held, missing * cost, reward);
        while (missing > 0)
        {
            if (TomestoneBudget.ShouldFarm(held, missing * cost, reward))
            {
                held += reward;
                runs++;
                Assert.True(held <= TomestoneBudget.Cap);
                continue;
            }

            var (_, amount) = Assert.Single(TomestoneBudget.Affordable([(1, missing, cost)], held));
            held -= amount * cost;
            missing -= amount;
        }

        Assert.Equal(expected, runs);
    }

    [Theory]
    [InlineData(150u, 0u, null)]
    [InlineData(0u, 10u, "nothing paid")]
    public void TheLoopAlternatesFarmingAndBuyingAndStopsWhenARunPaysNothing(uint paid, uint missingAfter, string? error)
    {
        uint held = 0, missing = 10;
        const uint cost = 300;
        var onFarmJob = false;
        StepAction Act(Action act, Func<bool> done)
        {
            var started = false;
            return new("act", () => { act(); started = true; return null; }, () => false, () => started && done(), () => { }, null, () => "nothing paid");
        }

        var loop = new ProgressLoop(() => now, () => missing == 0 && !onFarmJob, () => TomestoneBudget.Progress(held, missing * cost), () =>
        {
            if (missing == 0)
            {
                return ([Act(() => onFarmJob = false, () => !onFarmJob)], []);
            }

            if (TomestoneBudget.ShouldFarm(held, missing * cost, 150))
            {
                var before = held;
                return ([Act(() => { onFarmJob = true; held += paid; }, () => held > before)], []);
            }

            var amount = TomestoneBudget.Affordable([(1, missing, cost)], held)[0].Amount;
            return ([Act(() => { held -= amount * cost; missing -= amount; }, () => true)], []);
        });
        for (var frame = 0; frame < 1_000 && !loop.Finished; frame++)
        {
            now += 3_000;
            loop.Update();
        }

        Assert.True(loop.Finished);
        Assert.Equal(missingAfter, missing);
        Assert.Equal(error, loop.Error);
        Assert.Equal(error is not null, onFarmJob);
    }

    [Theory]
    [InlineData(0, false, 38)]
    [InlineData(0, true, 16)]
    [InlineData(38, true, 38)]
    [InlineData(15, true, 15)]
    public void ThePraetoriumWinsATieOnlyWhenItsCutscenesAreSkipped(uint chosen, bool skips, uint first)
    {
        TomestoneDuty[] duties = [new(38, 1110, 60, 142, 150), new(16, 1044, 50, 42, 150), new(15, 1043, 50, 42, 100)];
        Assert.Equal(first, TomestoneBudget.InOrder(duties, chosen, skips).First().Content);
        Assert.Equal(200u, TomestoneBudget.InOrder([.. duties, new(1, 1, 50, 42, 200)], 0, skips).First().Reward);
    }

    [Fact]
    public void BuysWhatTheHeldTomestonesCoverInOrder()
    {
        Assert.Equal([(1u, 2u), (3u, 1u)], TomestoneBudget.Affordable([(1, 2, 500), (2, 4, 600), (3, 5, 150)], 1_200));
        Assert.Equal(0u, TomestoneBudget.RunsLeft(1_500, 1_500, 150));
        Assert.False(TomestoneBudget.ShouldFarm(1_900, 4_500, 150));
    }
}
