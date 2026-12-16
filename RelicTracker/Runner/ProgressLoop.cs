namespace RelicTracker.Runner;

// Plan a round, run it, re-plan while `progress` keeps rising (Zodiac books, light, Mahatma).
// A round that moves nothing stops the loop with its leftovers.
public sealed class ProgressLoop(Func<long> clockMs, Func<bool> complete, Func<int> progress, Func<(List<StepAction> Actions, List<string> Manual)> plan) : IRun
{
    private readonly StepRunner runner = new(clockMs);
    private int? roundStart;

    public bool Finished { get; private set; }

    public string? CurrentLabel => runner.CurrentLabel;

    public string? CurrentStatus => runner.CurrentStatus;

    public string? Error { get; private set; }

    public IReadOnlyList<string> Manual => runner.Manual;

    public void Start()
    {
    }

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
        if (complete() || now <= roundStart)
        {
            Finished = true;
            return;
        }

        roundStart = now;
        var (actions, manual) = plan();
        runner.Start("round", actions, manual);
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
