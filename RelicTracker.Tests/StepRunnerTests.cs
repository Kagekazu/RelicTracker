using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class StepRunnerTests
{
    private long now;

    private sealed class FakeJob
    {
        public int Starts;
        public int Cancels;
        public bool Busy;
        public bool Done;
        public string? StartError;
    }

    private static StepAction Action(string label, FakeJob job) => new(
        label,
        () =>
        {
            job.Starts++;
            return job.StartError;
        },
        () => job.Busy,
        () => job.Done,
        () => job.Cancels++);

    private void Run(StepRunner runner, long ms)
    {
        for (long end = now + ms; now < end; now += 100)
        {
            runner.Update();
        }
    }

    [Fact]
    public void AnActionThatDrivesItselfFailsWithoutTheStartGrace()
    {
        var runner = new StepRunner(() => now);
        FakeJob loop = new(), plugin = new();
        runner.Start("k", [Action("loop", loop) with { DrivesItself = true }], []);
        Run(runner, 4_000);
        Assert.Equal("loop", runner.FailedAction);

        runner.Start("k", [Action("plugin", plugin)], []);
        Run(runner, 4_000);
        Assert.Null(runner.FailedAction);
    }

    [Fact]
    public void AThrowingActionStopsTheRunAndIsCancelled()
    {
        var runner = new StepRunner(() => now);
        FakeJob broken = new(), next = new();
        runner.Start("k", [Action("broken", broken) with { IsBusy = () => throw new InvalidOperationException("boom") }, Action("next", next)], []);
        Run(runner, 1_000);

        Assert.Equal(("broken", "boom"), (runner.FailedAction, runner.Error));
        Assert.Equal((1, 0), (broken.Cancels, next.Starts));
        Assert.False(runner.IsRunning);
    }

    [Fact]
    public void RunsActionsInOrderAndWaitsForEachToSettle()
    {
        var runner = new StepRunner(() => now);
        FakeJob gather = new(), craft = new();
        runner.Start("k", [Action("gather", gather), Action("craft", craft)], ["trade"]);

        Run(runner, 100);
        Assert.Equal(1, gather.Starts);
        gather.Busy = true;
        Run(runner, 5_000);
        Assert.Equal(0, craft.Starts);

        gather.Busy = false;
        gather.Done = true;
        Run(runner, 3_000);
        Assert.Equal(1, craft.Starts);

        craft.Done = true;
        Run(runner, 15_000);
        Assert.True(runner.Finished);
        Assert.False(runner.IsRunning);
        Assert.Null(runner.FailedAction);
        Assert.Equal(["trade"], runner.Manual);
    }

    [Fact]
    public void ActionDoneWhenItGoesIdleMovesOnWithoutSettling()
    {
        var runner = new StepRunner(() => now);
        FakeJob gather = new(), craft = new();
        runner.Start("k", [Action("gather", gather), Action("craft", craft)], []);

        Run(runner, 100);
        gather.Busy = true;
        Run(runner, 1_000);
        gather.Busy = false;
        gather.Done = true;
        Run(runner, 300);

        Assert.Equal(1, craft.Starts);
    }

    [Fact]
    public void ActionThatGoesIdleUnfinishedStopsTheChain()
    {
        var runner = new StepRunner(() => now);
        FakeJob gather = new(), craft = new();
        runner.Start("k", [Action("gather", gather), Action("craft", craft)], []);

        Run(runner, 100);
        gather.Busy = true;
        Run(runner, 1_000);
        gather.Busy = false;
        Run(runner, 3_000);

        Assert.Equal("gather", runner.FailedAction);
        Assert.Null(runner.Error);
        Assert.False(runner.IsRunning);
        Assert.Equal(1, gather.Cancels);
        Assert.Equal(0, craft.Starts);
    }

    [Fact]
    public void UnfinishedActionReportsTheProvidersReason()
    {
        var runner = new StepRunner(() => now);
        FakeJob quest = new();
        runner.Start("k", [Action("quest", quest) with { WhyUnfinished = () => "no materials" }], []);

        Run(runner, 100);
        quest.Busy = true;
        Run(runner, 1_000);
        quest.Busy = false;
        Run(runner, 3_000);

        Assert.Equal("quest", runner.FailedAction);
        Assert.Equal("no materials", runner.Error);
    }

    [Fact]
    public void RefusedStartStopsWithTheReason()
    {
        var runner = new StepRunner(() => now);
        FakeJob fish = new() { StartError = "busy" };
        runner.Start("k", [Action("fish", fish)], []);

        Run(runner, 100);

        Assert.Equal("fish", runner.FailedAction);
        Assert.Equal("busy", runner.Error);
    }

    [Fact]
    public void AlreadyDoneActionIsSkippedAndStopCancelsOnlyTheRunningOne()
    {
        var runner = new StepRunner(() => now);
        FakeJob buy = new() { Done = true }, gather = new(), craft = new();
        runner.Start("k", [Action("buy", buy), Action("gather", gather), Action("craft", craft)], []);

        Run(runner, 300);
        Assert.Equal(0, buy.Starts);
        Assert.Equal(1, gather.Starts);

        runner.Stop();
        Assert.Equal(1, gather.Cancels);
        Assert.Equal(0, craft.Cancels);
        Assert.False(runner.IsRunning);
    }

    [Fact]
    public void ProviderThatNeverReportsBusyIsGivenTheStartGrace()
    {
        var runner = new StepRunner(() => now);
        FakeJob gather = new();
        runner.Start("k", [Action("gather", gather)], []);

        Run(runner, 25_000);
        Assert.True(runner.IsRunning);

        Run(runner, 10_000);
        Assert.Equal("gather", runner.FailedAction);
        Assert.Equal(1, gather.Cancels);
    }

    [Fact]
    public void KeepsTheLabelsAndCountsFinishedActions()
    {
        var runner = new StepRunner(() => now);
        FakeJob buy = new() { Done = true }, gather = new(), craft = new();
        runner.Start("k", [Action("buy", buy), Action("gather", gather) with { Quiet = true }, Action("craft", craft)], []);

        Run(runner, 300);
        Assert.Equal(["buy", "gather", "craft"], runner.Labels);
        Assert.Equal([false, true, false], runner.Quiet);
        Assert.Equal(1, runner.Done);
        Assert.Equal("gather", runner.CurrentLabel);
        Assert.True(runner.CurrentElapsedMs > 0);

        Run(runner, 35_000);
        Assert.Equal("gather", runner.FailedAction);
        Assert.Equal(1, runner.Done);
        Assert.Equal(3, runner.Labels.Count);

        runner.Clear();
        Assert.Empty(runner.Labels);
        Assert.Equal(0, runner.Done);
    }

    [Fact]
    public void AWrappedActionWaitsForTheTripAndReportsAFailedOne()
    {
        FakeJob trip = new() { Busy = true }, gather = new();
        var wrapped = StepRunner.Wrap(() => now, Action("gather", gather), inner =>
        {
            inner.Start("g", [Action("trip", trip) with { DrivesItself = true, WhyUnfinished = () => "no visits" }, Action("gather", gather)], []);
            return null;
        });
        var runner = new StepRunner(() => now);
        runner.Start("k", [wrapped], []);
        Run(runner, 60_000);
        Assert.Equal((0, "trip"), (gather.Starts, runner.CurrentStatus));

        (trip.Busy, trip.Done) = (false, true);
        Run(runner, 1_000);
        Assert.Equal(1, gather.Starts);
        gather.Done = true;
        Run(runner, 4_000);
        Assert.True(runner.Finished);

        (trip.Done, gather.Done) = (false, false);
        runner.Start("k", [wrapped], []);
        Run(runner, 10_000);
        Assert.Equal((1, "trip: no visits"), (gather.Starts, runner.Error));

        trip.StartError = "not loaded";
        Assert.Equal("trip: not loaded", wrapped.Start());
    }
}
