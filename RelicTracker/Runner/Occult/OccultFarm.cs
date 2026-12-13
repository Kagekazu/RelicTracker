namespace RelicTracker.Runner.Occult;

public interface IOccultWorld
{
    uint Territory { get; }
    bool QuestAccepted { get; }
    string? StartQuest();
    bool QuestRunning { get; }
    void StopQuest();
    bool Queued { get; }
    void LeaveQueue();
    bool PopShown { get; }
    void Commence();
    bool FarmReady { get; }
    string? StartFarm();
    bool Farming { get; }
    void StopFarm();
}

public enum OccultFailure { None, Quest, Entry, Queue, Farm, OtherQueue }

// Farms one Occult Crescent drop: accept the quest that makes it drop, queue at Jeffroy, enter the Horn, let BOCCHI farm until `done`.
public sealed class OccultFarm(IOccultWorld world, Func<long> clockMs, uint horn, Func<TalkTrade> entry, Func<bool> done) : IRun
{
    private const long QuestTimeoutMs = 10 * 60_000;
    private const long QuestStartGraceMs = 10_000;
    private const long QueueTimeoutMs = 30 * 60_000;
    private const long TransferMs = 3 * 60_000;
    private const long QueueSettleMs = 20_000;
    private const long FarmReadyMs = 90_000;
    private const long FarmStartGraceMs = 10_000;
    private const long RetryMs = 3_000;
    private const long DoneCheckMs = 1_000;
    private const int EntryAttempts = 3;
    private const int Rejoins = 3;

    private enum Phase { Quest, Enter, Queue, Farm, Done }

    private Phase phase;
    private long phaseStarted;
    private long lastAction = long.MinValue;
    private long lastDoneCheck = long.MinValue;
    private long commencedAt = long.MinValue;
    private long farmStartedAt = long.MinValue;
    private bool questStarted;
    private int entryAttempts;
    private int rejoins;
    private TalkTrade? talk;

    public bool Finished => phase == Phase.Done;

    public OccultFailure Failure { get; private set; }

    public string? Detail { get; private set; }

    public void Start()
    {
        Next(Phase.Quest);
        if (world.Territory != horn && world.Queued)
        {
            Fail(OccultFailure.OtherQueue, null);
        }
    }

    public void Update()
    {
        if (Finished)
        {
            return;
        }

        var now = clockMs();
        if (lastDoneCheck == long.MinValue || now - lastDoneCheck >= DoneCheckMs)
        {
            lastDoneCheck = now;
            if (done())
            {
                Abort();
                return;
            }
        }

        var elapsed = now - phaseStarted;
        switch (phase)
        {
            case Phase.Quest:
                UpdateQuest(elapsed);
                break;
            case Phase.Enter:
                UpdateEnter();
                break;
            case Phase.Queue:
                UpdateQueue(now, elapsed);
                break;
            case Phase.Farm:
                UpdateFarm(now, elapsed);
                break;
        }
    }

    private void UpdateQuest(long elapsed)
    {
        if (world.QuestAccepted)
        {
            if (questStarted)
            {
                questStarted = false;
                world.StopQuest();
            }

            Next(Phase.Enter);
        }
        else if (!questStarted)
        {
            questStarted = true;
            if (world.StartQuest() is { } error)
            {
                Fail(OccultFailure.Quest, error);
            }
        }
        else if (elapsed > QuestTimeoutMs || (elapsed > QuestStartGraceMs && !world.QuestRunning))
        {
            Fail(OccultFailure.Quest, null);
        }
    }

    private void UpdateEnter()
    {
        if (world.Territory == horn)
        {
            talk?.Abort();
            talk = null;
            Next(Phase.Farm);
            return;
        }

        if (talk is null)
        {
            entryAttempts++;
            talk = entry();
            talk.Start();
        }

        talk.Update();
        if (!talk.Finished)
        {
            return;
        }

        var failure = talk.Failure;
        var detail = talk.Detail;
        talk = null;
        if (failure == TradeFailure.None)
        {
            Next(Phase.Queue);
        }
        else if (entryAttempts >= EntryAttempts)
        {
            Fail(OccultFailure.Entry, detail);
        }
    }

    private void UpdateQueue(long now, long elapsed)
    {
        if (world.Territory == horn)
        {
            Next(Phase.Farm);
            return;
        }

        if (world.PopShown)
        {
            if (Due(now))
            {
                world.Commence();
                commencedAt = now;
            }

            return;
        }

        // After Commence the pop closes and the queue clears while the zone loads.
        if (commencedAt != long.MinValue && now - commencedAt < TransferMs)
        {
            return;
        }

        if (elapsed > QueueTimeoutMs)
        {
            Fail(OccultFailure.Queue, null);
        }
        else if (!world.Queued && elapsed > QueueSettleMs)
        {
            commencedAt = long.MinValue;
            if (entryAttempts >= EntryAttempts)
            {
                Fail(OccultFailure.Queue, null);
            }
            else
            {
                Next(Phase.Enter);
            }
        }
    }

    private void UpdateFarm(long now, long elapsed)
    {
        // The instance can close or the player can be dropped out; queue back in rather than give up.
        if (world.Territory != horn)
        {
            if (farmStartedAt != long.MinValue)
            {
                world.StopFarm();
                farmStartedAt = long.MinValue;
            }

            if (++rejoins > Rejoins)
            {
                Fail(OccultFailure.Farm, null);
                return;
            }

            entryAttempts = 0;
            commencedAt = long.MinValue;
            Next(Phase.Enter);
        }
        else if (farmStartedAt == long.MinValue)
        {
            if (world.FarmReady)
            {
                farmStartedAt = now;
                if (world.StartFarm() is { } error)
                {
                    Fail(OccultFailure.Farm, error);
                }
            }
            else if (elapsed > FarmReadyMs)
            {
                Fail(OccultFailure.Farm, null);
            }
        }
        else if (!world.Farming && now - farmStartedAt > FarmStartGraceMs)
        {
            Fail(OccultFailure.Farm, null);
        }
    }

    public void Abort()
    {
        talk?.Abort();
        talk = null;
        if (questStarted)
        {
            questStarted = false;
            world.StopQuest();
        }

        if (farmStartedAt != long.MinValue)
        {
            world.StopFarm();
        }

        if (phase is Phase.Enter or Phase.Queue && world.Territory != horn && world.Queued && commencedAt == long.MinValue)
        {
            world.LeaveQueue();
        }

        phase = Phase.Done;
    }

    private bool Due(long now)
    {
        if (lastAction != long.MinValue && now - lastAction < RetryMs)
        {
            return false;
        }

        lastAction = now;
        return true;
    }

    private void Next(Phase next)
    {
        phase = next;
        phaseStarted = clockMs();
        lastAction = long.MinValue;
    }

    private void Fail(OccultFailure failure, string? detail)
    {
        Abort();
        Failure = failure;
        Detail = detail;
    }
}
