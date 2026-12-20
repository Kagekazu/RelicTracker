using RelicTracker.Runner.Crafting;
using Xunit;

namespace RelicTracker.Tests;

public class AgedPartsTests
{
    private const uint Spear = 9531, Shaft = 9523, Ring = 9530, Eye = 9522;
    private readonly FakeWorld world = new();
    private long now;

    private sealed class FakeWorld : IDesynthWorld
    {
        public readonly Dictionary<uint, int> Bag = [];
        public int PartOnTry = 2;
        public bool Refuses;
        public int Confirms;
        private uint open;

        public bool Busy => false;
        public bool Mounted { get; private set; } = true;
        public void Dismount() => Mounted = false;
        public int Held(uint item) => Bag.GetValueOrDefault(item);
        public bool DialogOpen { get; private set; }
        public bool ResultOpen { get; private set; }
        public void CloseResult() => ResultOpen = false;

        public void Open(uint item)
        {
            Assert.False(Mounted);
            Assert.False(ResultOpen);
            open = item;
            DialogOpen = true;
        }

        public void Confirm()
        {
            Confirms++;
            DialogOpen = false;
            if (Refuses)
            {
                return;
            }

            Bag[open]--;
            ResultOpen = true;
            if (Confirms % PartOnTry == 0)
            {
                var part = AgedParts.Sources.First(entry => entry.Value == open).Key;
                Bag[part] = Bag.GetValueOrDefault(part) + 1;
            }
        }
    }

    private DesynthRun Run(params DesynthPart[] parts)
    {
        DesynthRun run = new(world, () => now, parts);
        run.Start();
        for (var frame = 0; frame < 500 && !run.Finished; frame++)
        {
            now += 500;
            run.Update();
        }

        Assert.True(run.Finished);
        return run;
    }

    [Fact]
    public void StopsAsSoonAsThePartIsThere()
    {
        world.Bag[Spear] = 10;
        Assert.Equal(DesynthFailure.None, Run(new DesynthPart(Spear, Shaft, 1)).Failure);
        Assert.Equal((8, 1), (world.Held(Spear), world.Held(Shaft)));
        Assert.False(world.ResultOpen);
    }

    [Fact]
    public void EndsWhenTheItemsRunOut()
    {
        world.PartOnTry = 100;
        world.Bag[Spear] = 3;
        Assert.Equal((DesynthFailure.None, 3), (Run(new DesynthPart(Spear, Shaft, 1)) is var run ? run.Failure : default, world.Confirms));
    }

    [Fact]
    public void ARefusedDesynthesisFailsInsteadOfLooping()
    {
        world.Refuses = true;
        world.Bag[Spear] = 3;
        Assert.Equal(DesynthFailure.NotDone, Run(new DesynthPart(Spear, Shaft, 1)).Failure);
        Assert.Equal(1, world.Confirms);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2_999, 0)]
    [InlineData(9_000, 3)]
    [InlineData(1_000_000, 9)]
    [InlineData(6_000, 2)]
    public void PurchasesNeverPassTheLimit(int gil, int bought) =>
        Assert.Equal(bought, AgedParts.Purchases([(Spear, 1), (Ring, 2)], gil).Values.Sum());

    [Fact]
    public void ManyMissingPartsAreStillBoughtAFewAtATime() =>
        Assert.Equal(10, AgedParts.Purchases([(Spear, 7)], 1_000_000)[Spear]);

    [Fact]
    public void ATightBudgetIsSharedBetweenTheParts()
    {
        var buy = AgedParts.Purchases([(Spear, 1), (Ring, 2)], 4 * AgedParts.Price);
        Assert.Equal((2, 2), (buy[Spear], buy[Ring]));
        Assert.Equal(Ring, AgedParts.Sources[Eye]);
    }
}
