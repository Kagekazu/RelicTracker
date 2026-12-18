namespace RelicTracker.Runner;

// Queues an unsynced duty itself when the plugin running it hasn't got it queued in time; never again once the player is in.
public sealed class QueueBackup(Func<long> clockMs, Func<bool> inDuty, Func<bool> queued, Action queue)
{
    public const long WaitMs = 15_000;

    private long? waitingSince;
    private bool entered;

    public void Update()
    {
        entered |= inDuty();
        if (entered)
        {
            return;
        }

        var now = clockMs();
        if (queued())
        {
            waitingSince = null;
            return;
        }

        waitingSince ??= now;
        if (now - waitingSince >= WaitMs)
        {
            waitingSince = now;
            queue();
        }
    }
}
