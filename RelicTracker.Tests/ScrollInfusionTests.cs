using RelicTracker.Runner.Scrolls;
using Xunit;

namespace RelicTracker.Tests;

public class ScrollInfusionTests
{
    // Relic3Rate column and Relic3RatePattern of a two-handed weapon: 11 infusions per grade, 44 at most.
    private static readonly int[] Grade = [100, 100, 100, 100, 100, 100, 96, 90, 82, 72, 60];

    private static ScrollStat Stat(uint param, int cap = 44) => new(param, [param * 10, (param * 10) + 1, (param * 10) + 2, (param * 10) + 3],
        [.. Enumerable.Range(0, cap).Select(step => Grade[step % 11])], [.. Enumerable.Range(0, cap).Select(step => step / 11)]);

    private static readonly ScrollStat[] Stats = [Stat(1), Stat(2), Stat(3), Stat(4, 31), Stat(5), Stat(6), Stat(7)];
    private static readonly int[] Empty = new int[7];

    private static int[]? Plan(int[] infused, Func<uint, bool>? allowed = null, Func<uint, int>? held = null) =>
        ScrollPlan.Targets(Stats, infused, 75, allowed ?? (_ => true), held ?? (_ => 0));

    [Fact]
    public void TheCheapestPlanFillsTheScrollWithAtMostFiveStats()
    {
        var plan = Plan(Empty)!;
        Assert.Equal(75, plan.Sum());
        Assert.True(plan.Count(target => target > 0) <= 5);
        Assert.InRange(ScrollPlan.Needs(Stats, Empty, plan).Values.Sum(), 75, 85);
    }

    [Fact]
    public void OnlyTheChosenStatsAreUsedAndTooFewIsRefused()
    {
        Assert.Equal([44, 0, 0, 31, 0, 0, 0], Plan(Empty, stat => stat is 1 or 4)!);
        Assert.Null(Plan(Empty, stat => stat == 1));
    }

    [Fact]
    public void WhatIsAlreadyInfusedStaysAndTakesASlot()
    {
        int[] infused = [0, 3, 3, 3, 3, 3, 0];
        var plan = Plan(infused, stat => stat is 1 or 2 or 3)!;
        Assert.Equal(0, plan[0]);
        Assert.Equal([3, 3, 3], plan[3..6]);
        Assert.Equal(75, plan.Sum());
    }

    [Fact]
    public void MateriaInTheBagsComesFirst()
    {
        var plan = Plan(Empty, held: materia => materia / 10 is 6 or 7 ? 99 : 0)!;
        Assert.Equal(75, plan[5] + plan[6]);
    }

    [Fact]
    public void TheNextMateriaHasTheGradeTheStatIsAt()
    {
        int[] infused = [11, 0, 0, 0, 0, 0, 0];
        int[] targets = [44, 31, 0, 0, 0, 0, 0];
        Assert.Equal((11u, 1), ScrollPlan.Next(Stats, infused, targets, _ => 1));
        Assert.Equal((20u, 4), ScrollPlan.Next(Stats, infused, targets, materia => materia == 20 ? 1 : 0));
        Assert.Null(ScrollPlan.Next(Stats, infused, targets, materia => materia == 10 ? 1 : 0));
    }

    private sealed class FakeWindow : IScrollWorld
    {
        public Dictionary<uint, int> Bags = new() { [10] = 3 };
        public Queue<bool> Risky = new();
        public string Question = "risk";
        public bool Offers = true, Opens = true, Answers = true;
        public int Infused, Confirms, Accepted;
        private bool asking;

        public bool Busy => false;
        public bool Mounted { get; set; }
        public void Dismount() => Mounted = false;
        public bool WindowOpen { get; private set; }
        public void OpenWindow(uint scroll) => WindowOpen = Opens;
        public bool Select(int entry) => Offers;
        public string? QuestionText => asking ? Question : null;
        public bool IsRiskQuestion(string question) => question == "risk";
        public int Held(uint item) => Bags.GetValueOrDefault(item);
        public void CloseWindow() => WindowOpen = false;

        public void Confirm()
        {
            Confirms++;
            if (Risky.TryDequeue(out var risky) && risky)
            {
                asking = true;
                return;
            }

            Infuse();
        }

        public void AcceptRisk()
        {
            Accepted++;
            asking = false;
            Infuse();
        }

        private void Infuse()
        {
            WindowOpen = false;
            if (Answers)
            {
                Bags[10]--;
                Infused++;
            }
        }
    }

    private static ScrollInfusion Run(FakeWindow window, int wanted = 3)
    {
        var now = 0L;
        var run = new ScrollInfusion(window, () => now, () => window.Infused < wanted && window.Held(10) > 0 ? new ScrollStep(1, 10, 0) : null);
        run.Start();
        for (var tick = 0; tick < 3_000 && !run.Finished; tick++)
        {
            run.Update();
            now += 100;
        }

        Assert.True(run.Finished);
        return run;
    }

    [Fact]
    public void InfusesUntilNothingIsLeftToDoAndAcceptsTheRisk()
    {
        var window = new FakeWindow { Mounted = true, Risky = new([false, true, false]) };
        Assert.Equal(InfusionFailure.None, Run(window).Failure);
        Assert.Equal((3, 3, 1, 0), (window.Infused, window.Confirms, window.Accepted, window.Held(10)));
    }

    [Fact]
    public void AnUnknownQuestionIsNotAnswered()
    {
        var window = new FakeWindow { Question = "Discard it?", Risky = new([true]) };
        var run = Run(window);
        Assert.Equal((InfusionFailure.Question, "Discard it?"), (run.Failure, run.Detail));
        Assert.Equal(0, window.Accepted);
    }

    [Fact]
    public void StopsWithoutConfirmingTwiceWhenNothingHappens()
    {
        var silent = new FakeWindow { Answers = false };
        Assert.Equal((InfusionFailure.NotInfused, 1), (Run(silent).Failure, silent.Confirms));
        Assert.Equal(InfusionFailure.NoWindow, Run(new() { Opens = false }).Failure);
        var refused = new FakeWindow { Offers = false };
        Assert.Equal((InfusionFailure.NotOffered, 0), (Run(refused).Failure, refused.Confirms));
    }
}
