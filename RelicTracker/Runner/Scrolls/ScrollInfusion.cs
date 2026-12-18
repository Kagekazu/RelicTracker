namespace RelicTracker.Runner.Scrolls;

public readonly record struct ScrollStep(uint Scroll, uint Materia, int Entry);

public interface IScrollWorld
{
    bool Busy { get; }
    bool Mounted { get; }
    void Dismount();
    bool WindowOpen { get; }
    void OpenWindow(uint scroll);
    bool Select(int entry);
    void Confirm();
    void CloseWindow();
    string? QuestionText { get; }
    bool IsRiskQuestion(string question);
    void AcceptRisk();
    int Held(uint item);
}

public enum InfusionFailure { None, Busy, NoWindow, NotOffered, Question, NotInfused }

// Infuses a Sphere Scroll one materia at a time through its own window; `next` reads the scroll and the bags again for every one.
public sealed class ScrollInfusion(IScrollWorld world, Func<long> clockMs, Func<ScrollStep?> next, Action<string>? log = null)
    : PhasedRun<ScrollInfusion.Phase, InfusionFailure>(clockMs, RetryMs, Phase.Done)
{
    private const long RetryMs = 3_000;
    private const long BusyTimeoutMs = 60_000;
    private const long WindowTimeoutMs = 15_000;
    private const long ResultTimeoutMs = 20_000;
    private const long SettleMs = 500;

    public enum Phase { Pick, Open, Select, Confirm, Result, Done }

    private ScrollStep step;
    private int heldBefore;
    private bool accepted;

    public override void Update()
    {
        if (Finished)
        {
            return;
        }

        var elapsed = Now - PhaseStarted;
        switch (CurrentPhase)
        {
            case Phase.Pick:
                Pick(elapsed);
                break;
            case Phase.Open:
                if (world.WindowOpen)
                {
                    Next(Phase.Select);
                }
                else if (elapsed > WindowTimeoutMs)
                {
                    Fail(InfusionFailure.NoWindow);
                }
                else if (Due())
                {
                    world.OpenWindow(step.Scroll);
                }

                break;
            case Phase.Select:
                if (elapsed < SettleMs)
                {
                    break;
                }

                if (world.Select(step.Entry))
                {
                    Next(Phase.Confirm);
                }
                else if (elapsed > WindowTimeoutMs)
                {
                    Fail(InfusionFailure.NotOffered);
                }

                break;
            case Phase.Confirm:
                if (elapsed >= SettleMs)
                {
                    heldBefore = world.Held(step.Materia);
                    accepted = false;
                    world.Confirm();
                    Next(Phase.Result);
                }

                break;
            case Phase.Result:
                Result(elapsed);
                break;
        }
    }

    private void Pick(long elapsed)
    {
        if (world.WindowOpen)
        {
            // It can belong to another scroll.
            if (Due())
            {
                world.CloseWindow();
            }
        }
        else if (world.Mounted)
        {
            if (Due())
            {
                world.Dismount();
            }
        }
        else if (!world.Busy)
        {
            if (next() is { } found)
            {
                step = found;
                log?.Invoke($"Scroll {step.Scroll}: infusing materia {step.Materia} (entry {step.Entry}), {world.Held(step.Materia)} held");
                Next(Phase.Open);
            }
            else
            {
                Next(Phase.Done);
            }

            return;
        }

        if (elapsed > BusyTimeoutMs)
        {
            Fail(InfusionFailure.Busy);
        }
    }

    // Both outcomes use up the materia, so its count dropping is the answer. The confirm itself is never repeated.
    private void Result(long elapsed)
    {
        if (world.Held(step.Materia) < heldBefore)
        {
            Next(Phase.Pick);
        }
        else if (!accepted && world.QuestionText is { } question)
        {
            if (!world.IsRiskQuestion(question))
            {
                Detail = question;
                Fail(InfusionFailure.Question);
                return;
            }

            accepted = true;
            world.AcceptRisk();
        }
        else if (elapsed > ResultTimeoutMs)
        {
            Fail(InfusionFailure.NotInfused);
        }
    }

    public override void Abort()
    {
        if (!Finished)
        {
            world.CloseWindow();
            CurrentPhase = Phase.Done;
        }
    }

    private void Fail(InfusionFailure failure)
    {
        log?.Invoke($"Scroll {step.Scroll}: stopped in {CurrentPhase} ({failure}), window open {world.WindowOpen}, busy {world.Busy}");
        Failure = failure;
        Abort();
    }
}
