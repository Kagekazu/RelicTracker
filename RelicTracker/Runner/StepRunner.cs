namespace RelicTracker.Runner;

public sealed record StepAction(
    string Label,
    Func<string?> Start,
    Func<bool> IsBusy,
    Func<bool> IsDone,
    Action Cancel,
    Action? Finished = null,
    Func<string?>? WhyUnfinished = null,
    Func<string?>? Status = null,
    bool DrivesItself = false,
    bool Quiet = false,
    uint Duty = 0);

public enum ManualKind
{
    Task,
    TurnInAfterMaterials,
    OldRelicGone,
}

public readonly record struct ManualStep(string Text, string? Plugin = null, ManualKind Kind = ManualKind.Task)
{
    public static implicit operator ManualStep(string text) => new(text);

    public override string ToString() => Text;
}

public sealed class StepRunner(Func<long> clockMs)
{
    // Plugins can take a while (travel, teleports) to report busy after accepting work.
    private const long StartGraceMs = 30_000;
    private const long IdleSettleMs = 2_000;
    private const long DoneCheckMs = 1_000;

    private readonly Queue<StepAction> queue = new();
    private StepAction? current;
    private bool sawBusy;
    private long startedAt;
    private long idleSince = -1;
    private long doneCheckedAt;

    public string? Key { get; private set; }

    public bool IsRunning => current is not null || queue.Count > 0;

    public string? CurrentLabel => current?.Label;

    public string? CurrentStatus => current?.Status?.Invoke();

    public string? FailedAction { get; private set; }

    public string? Error { get; private set; }

    public bool Finished { get; private set; }

    public IReadOnlyList<ManualStep> Manual { get; private set; } = [];

    public IReadOnlyList<string> Labels { get; private set; } = [];

    public IReadOnlyList<bool> Quiet { get; private set; } = [];

    public int Done { get; private set; }

    public long CurrentElapsedMs => current is null ? 0 : clockMs() - startedAt;

    public static StepAction Wrap(Func<long> clockMs, StepAction last, Func<StepRunner, string?> start)
    {
        var runner = new StepRunner(clockMs);
        bool OnLast() => runner.Done == runner.Labels.Count - 1;
        string? Why() => runner.FailedAction is { } failed && !OnLast()
            ? runner.Error is { } error ? $"{failed}: {error}" : failed
            : runner.Error ?? last.WhyUnfinished?.Invoke();

        return last with
        {
            Start = () =>
            {
                if (start(runner) is { } error)
                {
                    return error;
                }

                runner.Update();
                return runner.FailedAction is null ? null : Why();
            },
            IsBusy = () =>
            {
                runner.Update();
                return runner.IsRunning;
            },
            Cancel = runner.Stop,
            Finished = null,
            WhyUnfinished = Why,
            Status = () => runner.CurrentLabel is not { } now ? null
                : OnLast() ? runner.CurrentStatus
                : runner.CurrentStatus is { } status ? $"{now}: {status}" : now,
            DrivesItself = true,
        };
    }

    public void Start(string key, IEnumerable<StepAction> actions, IReadOnlyList<ManualStep> manual)
    {
        Clear();
        Key = key;
        Manual = manual;
        foreach (var action in actions)
        {
            queue.Enqueue(action);
        }

        Labels = [.. queue.Select(action => action.Label)];
        Quiet = [.. queue.Select(action => action.Quiet)];
        Finished = queue.Count == 0;
    }

    public void Stop()
    {
        current?.Cancel();
        current = null;
        queue.Clear();
    }

    public void Clear()
    {
        Stop();
        Key = null;
        FailedAction = null;
        Error = null;
        Finished = false;
        Manual = [];
        Labels = [];
        Quiet = [];
        Done = 0;
    }

    public void Update()
    {
        try
        {
            Advance();
        }
        catch (Exception ex)
        {
            var failed = current;
            current = null;
            queue.Clear();
            FailedAction = failed?.Label;
            Error = ex.Message;
            failed?.Cancel();
        }
    }

    private void Advance()
    {
        if (current is null)
        {
            if (queue.Count == 0)
            {
                return;
            }

            current = queue.Dequeue();
            if (current.IsDone())
            {
                Complete();
                return;
            }

            string? error;
            try
            {
                error = current.Start();
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }

            if (error is not null)
            {
                Fail(error);
                return;
            }

            startedAt = doneCheckedAt = clockMs();
            sawBusy = current.DrivesItself;
            idleSince = -1;
            return;
        }

        long now = clockMs();
        if (current.IsBusy())
        {
            sawBusy = true;
            idleSince = -1;
            return;
        }

        if (!sawBusy && now - startedAt < StartGraceMs)
        {
            if (now - doneCheckedAt < DoneCheckMs)
            {
                return;
            }

            doneCheckedAt = now;
            if (!current.IsDone())
            {
                return;
            }
        }

        if (idleSince < 0)
        {
            idleSince = now;
            if (current.IsDone())
            {
                Complete();
            }

            return;
        }

        if (now - idleSince < IdleSettleMs)
        {
            return;
        }

        if (!current.IsDone())
        {
            var why = current.WhyUnfinished?.Invoke();
            current.Cancel();
            Fail(why);
            return;
        }

        Complete();
    }

    private void Complete()
    {
        current?.Finished?.Invoke();
        current = null;
        Done++;
        Finished = queue.Count == 0;
    }

    private void Fail(string? error)
    {
        FailedAction = current?.Label;
        current?.Finished?.Invoke();
        current = null;
        queue.Clear();
        Error = error;
    }
}
