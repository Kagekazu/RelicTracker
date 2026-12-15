namespace RelicTracker.Runner;

// A run that goes through phases and repeats an action that didn't take until the phase moves on.
public abstract class PhasedRun<TPhase, TFailure>(Func<long> clockMs, long retryMs, TPhase done) : IRun
    where TPhase : struct, Enum
    where TFailure : struct, Enum
{
    protected TPhase CurrentPhase;
    protected long PhaseStarted;
    protected long LastAction = long.MinValue;

    public bool Finished => EqualityComparer<TPhase>.Default.Equals(CurrentPhase, done);

    public TFailure Failure { get; protected set; }

    public string? Detail { get; protected set; }

    protected long Now => clockMs();

    public virtual void Start() => PhaseStarted = Now;

    public abstract void Update();

    public abstract void Abort();

    protected bool Due()
    {
        var now = Now;
        if (LastAction != long.MinValue && now - LastAction < retryMs)
        {
            return false;
        }

        LastAction = now;
        return true;
    }

    protected virtual void Next(TPhase next)
    {
        CurrentPhase = next;
        PhaseStarted = Now;
        LastAction = long.MinValue;
    }
}
