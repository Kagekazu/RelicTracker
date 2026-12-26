using RelicTracker.Framework;
using RelicTracker.Runner.Collectables;
using Xunit;

namespace RelicTracker.Tests;

public sealed class CollectableValueTests
{
    private static readonly ComponentSource Splendorous = new(38796, 1000, 3, 0, [new(570, 1)]);

    private static uint Value(ComponentSource source, params int[] collectability) =>
        CollectableValue.Of(source, minimum => (uint)collectability.Count(entry => entry >= minimum));

    [Fact]
    public void LowerCollectables_CountForWhatTheyGive()
    {
        Assert.Equal(0u, Value(Splendorous, 569));
        Assert.Equal(1u, Value(Splendorous, 999));
        Assert.Equal(5u, Value(Splendorous, 1000, 570, 700));
        Assert.Equal(10u, Value(new(1, 720, 5, 0, [new(360, 2), new(540, 3)]), 720, 540, 360));
        Assert.Equal(570, Splendorous.LowestCollectability);
    }

    [Theory]
    [InlineData(0u, 0u, 70u, 0u, 0u)]
    [InlineData(35u, 0u, 70u, 0u, 11u)]
    [InlineData(2u, 1u, 70u, 1u, 0u)]
    [InlineData(200u, 9u, 70u, 3u, 66u)]
    [InlineData(200u, 10u, 70u, 4u, 66u)]
    [InlineData(210u, 0u, 70u, 0u, 70u)]
    public void Toward_IsCoveredOnlyWithEnoughComponents(uint owned, uint value, uint need, uint held, uint credit) =>
        Assert.Equal((need, held, credit), CollectableValue.Toward(210, 3, owned, value));

    [Fact]
    public void Toward_UnevenNeedIsCoveredByTheExactAmount() => Assert.Equal((4u, 1u, 3u), CollectableValue.Toward(10, 3, 9, 1));
}
