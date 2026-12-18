using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class QueueBackupTests
{
    private long now;
    private bool inDuty, queued;
    private int queues;

    private void Run(QueueBackup backup, long ms)
    {
        for (var end = now + ms; now < end; now += 1_000)
        {
            backup.Update();
        }
    }

    [Fact]
    public void OnlyStepsInWhenNothingIsQueuedInTimeAndNeverAfterEntering()
    {
        var backup = new QueueBackup(() => now, () => inDuty, () => queued, () => queues++);
        Run(backup, QueueBackup.WaitMs);
        Assert.Equal(0, queues);
        Run(backup, 1_000);
        Assert.Equal(1, queues);
        Run(backup, QueueBackup.WaitMs);
        Assert.Equal(2, queues);

        queued = true;
        Run(backup, 60_000);
        Assert.Equal(2, queues);

        (queued, inDuty) = (false, true);
        Run(backup, 60_000);
        inDuty = false;
        Run(backup, 60_000);
        Assert.Equal(2, queues);
    }
}
