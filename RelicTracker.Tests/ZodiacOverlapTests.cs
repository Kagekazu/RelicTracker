using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class ZodiacOverlapTests
{
    private static readonly HashSet<uint> None = [];

    private static (uint Quest, byte Sequence)? Stop(uint dungeon, byte now, params uint[] before) =>
        ZodiacOverlap.StopFor(dungeon, _ => now, before.Length == 0 ? None : before.ToHashSet()) is var (quest, sequence) ? (quest.Id, sequence) : null;

    [Fact]
    public void BooksComeInTheWikisOrder()
    {
        int[] books = [3, 3, 2, 1], done = [0, 0, 0, 0];
        List<int> order = [];
        while (ZodiacOverlap.NextCategory(books, done) is var next and >= 0)
        {
            order.Add(next);
            done[next]++;
        }

        Assert.Equal([1, 3, 2, 1, 0, 0, 2, 0, 1], order);
    }

    [Fact]
    public void BooksLeftOverByAnotherOrderStillComeUp()
    {
        Assert.Equal(1, ZodiacOverlap.NextCategory([3, 3, 2, 1], [2, 0, 1, 1]));
        Assert.Equal(0, ZodiacOverlap.NextCategory([3, 2, 1, 1], [2, 2, 1, 1]));
        Assert.Equal(-1, ZodiacOverlap.NextCategory([3, 3, 2, 1], [3, 3, 2, 1]));
    }

    [Fact]
    public void AQuestIsBroughtToItsDungeonOnlyWhenNothingElseHasToRunFirst()
    {
        Assert.Equal((357u, (byte)2), Stop(13, 0));
        Assert.Null(Stop(13, 2));
        Assert.Null(Stop(21, 2));
        Assert.Equal((357u, (byte)4), Stop(21, 3));
        Assert.Equal((359u, (byte)3), Stop(18, 1, 10));
        Assert.Null(Stop(18, 1));
        Assert.Null(Stop(13, ZodiacOverlap.HandedIn));
        Assert.Null(Stop(1, 0));
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(0, 1, true)]
    [InlineData(1, 0, false)]
    [InlineData(0, 2, false)]
    public void FirstItemsAreBoughtOnceEvenAfterTheHandIn(int held, byte sequence, bool needs) => Assert.Equal(needs, ZodiacOverlap.NeedsFirstItem(held, sequence));

    [Fact]
    public void DeliveredItemsAreNotOwedAgain()
    {
        Assert.Equal(0u, ZodiacOverlap.Delivered(9539, _ => 1));
        Assert.Equal(2u, ZodiacOverlap.Delivered(9539, _ => 2));
        Assert.Equal(1u, ZodiacOverlap.Delivered(9542, quest => (byte)(quest == 358 ? 4 : 0)));
        Assert.Equal(0u, ZodiacOverlap.Delivered(9543, _ => ZodiacOverlap.HandedIn));
    }
}
