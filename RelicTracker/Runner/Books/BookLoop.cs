namespace RelicTracker.Runner.Books;

// Trials of the Braves: plan a round (get a book, work its objectives), run it, re-plan while books keep completing.
// `progress` must rise when anything in a book gets done; a round that moves nothing stops the loop with its leftovers.
public sealed class BookLoop(Func<long> clockMs, Func<bool> complete, Func<int> progress, Func<(List<StepAction> Actions, List<string> Manual)> plan)
{
    private readonly StepRunner runner = new(clockMs);
    private int roundStart = -1;

    public bool Finished { get; private set; }

    public string? CurrentLabel => runner.CurrentLabel;

    public string? Error { get; private set; }

    public IReadOnlyList<string> Manual => runner.Manual;

    public void Update()
    {
        if (Finished)
        {
            return;
        }

        runner.Update();
        if (runner.IsRunning)
        {
            return;
        }

        if (runner.FailedAction is not null)
        {
            Error = runner.Error ?? runner.FailedAction;
            Finished = true;
            return;
        }

        var now = progress();
        if (complete() || (roundStart >= 0 && now <= roundStart))
        {
            Finished = true;
            return;
        }

        roundStart = now;
        var (actions, manual) = plan();
        runner.Start("book-round", actions, manual);
        if (actions.Count == 0)
        {
            Finished = true;
        }
    }

    public void Abort()
    {
        runner.Stop();
        Finished = true;
    }
}
