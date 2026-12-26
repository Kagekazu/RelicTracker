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

public enum OccultFailure { None, Quest, Entry, Queue, Farm, OtherQueue, NoGain }

public sealed class OccultFarm(IOccultWorld world, Func<long> clockMs, uint horn, Func<TalkTrade> entry, Func<bool> done, OccultVisits? visits = null)
    : PhasedRun<OccultFarm.Phase, OccultFailure>(clockMs, RetryMs, Phase.Done)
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

    public enum Phase { Quest, Enter, Queue, Farm, Done }

    private long lastDoneCheck = long.MinValue;
    private long commencedAt = long.MinValue;
    private long farmStartedAt = long.MinValue;
    private bool questStarted;
    private int entryAttempts;
    private int rejoins;
    private TalkTrade? talk;

    public override void Start()
    {
        Next(Phase.Quest);
        if (world.Territory != horn && world.Queued)
        {
            Fail(OccultFailure.OtherQueue, null);
        }
    }

    public override void Update()
    {
        if (Finished)
        {
            return;
        }

        var now = Now;
        if (lastDoneCheck == long.MinValue || now - lastDoneCheck >= DoneCheckMs)
        {
            lastDoneCheck = now;
            if (done())
            {
                Abort();
                return;
            }
        }

        var elapsed = now - PhaseStarted;
        switch (CurrentPhase)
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
            if (Due())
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
        if (world.Territory != horn)
        {
            if (farmStartedAt != long.MinValue)
            {
                world.StopFarm();
                farmStartedAt = long.MinValue;
                if (visits?.EndedWithGain() == false)
                {
                    Fail(OccultFailure.NoGain, null);
                    return;
                }

                rejoins = visits is null ? rejoins : 0;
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
                visits?.Begin();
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

    public override void Abort()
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

        if (CurrentPhase is Phase.Enter or Phase.Queue && world.Territory != horn && world.Queued && commencedAt == long.MinValue)
        {
            world.LeaveQueue();
        }

        CurrentPhase = Phase.Done;
    }

    private void Fail(OccultFailure failure, string? detail)
    {
        Abort();
        Failure = failure;
        Detail = detail;
    }
}
