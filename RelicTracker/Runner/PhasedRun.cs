namespace RelicTracker.Runner;

// A run that goes through phases and repeats an action that didn't take until the phase moves on.
public abstract class PhasedRun<TPhase, TFailure>(Func<long> clockMs, long retryMs, TPhase done) : IRun
    where TPhase : struct, Enum
    where TFailure : struct, Enum
{
    protected TPhase phase;
    protected long phaseStarted;
    protected long lastAction = long.MinValue;

    public bool Finished => EqualityComparer<TPhase>.Default.Equals(phase, done);

    public TFailure Failure { get; protected set; }

    public string? Detail { get; protected set; }

    protected long Now => clockMs();

    public virtual void Start() => phaseStarted = Now;

    public abstract void Update();

    public abstract void Abort();

    protected bool Due()
    {
        var now = Now;
        if (lastAction != long.MinValue && now - lastAction < retryMs)
        {
            return false;
        }

        lastAction = now;
        return true;
    }

    protected virtual void Next(TPhase next)
    {
        phase = next;
        phaseStarted = Now;
        lastAction = long.MinValue;
    }
}
