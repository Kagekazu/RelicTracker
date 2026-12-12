using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class ProgressLoopTests
{
    private long now;
    private int progress;
    private int books;

    private StepAction Objective(int gain, bool fail = false) => new(
        "objective",
        () => fail ? "refused" : null,
        () => false,
        () =>
        {
            progress += gain;
            return true;
        },
        () => { });

    private void Run(ProgressLoop loop, int frames = 50)
    {
        for (var i = 0; i < frames && !loop.Finished; i++)
        {
            now += 3_000;
            loop.Update();
        }
    }

    [Fact]
    public void KeepsPlanningWhileBooksProgress()
    {
        var rounds = 0;
        var loop = new ProgressLoop(() => now, () => books >= 3, () => progress, () =>
        {
            rounds++;
            books++;
            return ([Objective(1)], []);
        });
        Run(loop);
        Assert.True(loop.Finished);
        Assert.Null(loop.Error);
        Assert.Equal(3, rounds);
    }

    [Fact]
    public void StopsWithLeftoversWhenARoundMovesNothing()
    {
        var rounds = 0;
        var loop = new ProgressLoop(() => now, () => false, () => progress, () =>
        {
            rounds++;
            return ([Objective(0)], ["Do the leve yourself"]);
        });
        Run(loop);
        Assert.True(loop.Finished);
        Assert.Equal(1, rounds);
        Assert.Equal(["Do the leve yourself"], loop.Manual);
    }

    [Fact]
    public void ARoundThatMovesNothingStopsTheLoopBelowZeroToo()
    {
        progress = -9_000;
        var rounds = 0;
        var loop = new ProgressLoop(() => now, () => false, () => progress, () =>
        {
            rounds++;
            return ([Objective(rounds < 3 ? 150 : 0)], []);
        });
        Run(loop, 100);
        Assert.True(loop.Finished);
        Assert.Equal(3, rounds);
    }

    [Fact]
    public void AFailedObjectiveEndsTheLoop()
    {
        var loop = new ProgressLoop(() => now, () => false, () => progress, () => ([new StepAction("dungeon", () => "refused", () => false, () => false, () => { })], []));
        Run(loop);
        Assert.True(loop.Finished);
        Assert.Equal("refused", loop.Error);
    }

    [Fact]
    public void NothingToDoFinishesAtOnce()
    {
        var loop = new ProgressLoop(() => now, () => true, () => progress, () => throw new InvalidOperationException("no plan expected"));
        Run(loop, 1);
        Assert.True(loop.Finished);
    }
}
