namespace RelicTracker.Runner.Collectables;

public interface ICollectablesWorld
{
    bool ShopOpen { get; }
    // The window's item rows: collectable item id and the agent index callback 12 takes.
    IReadOnlyList<(uint Item, uint AgentIndex)> Rows { get; }
    void SelectTab(int tab);
    void SelectRow(uint agentIndex);
    void TradeBest();
    string? QuestionText { get; }
    void AnswerYesNo(bool yes);
    void Close();
}

public enum HandInFailure { None, Open, NoRow, Stuck, Question }

public sealed record HandInSource(uint Collectable, Func<uint> Valid);

// Trade collectables for components at a CollectablesShop until `done`, one source collectable after another.
// Talking to the NPC (the TalkTrade from `open`) ends once the window is open.
public sealed class CollectableHandIn(ICollectablesWorld world, Func<long> clockMs, Func<TalkTrade> open, int tab, IReadOnlyList<HandInSource> sources, Func<bool> done) : IRun
{
    private const long StepMs = 1_500;
    private const long TradeTimeoutMs = 10_000;
    private const long RowWaitMs = 6_000;

    private enum Phase { Open, Tab, Pick, Trade, Done }

    private Phase phase;
    private long phaseStarted;
    private long lastAction = long.MinValue;
    private int source;
    private uint validBeforeTrade;
    private TalkTrade? talk;

    public bool Finished => phase == Phase.Done;

    public HandInFailure Failure { get; private set; }

    public string? Detail { get; private set; }

    public void Start()
    {
        phase = done() || !sources.Any(entry => entry.Valid() > 0) ? Phase.Done : Phase.Open;
        phaseStarted = clockMs();
    }

    public void Update()
    {
        if (Finished)
        {
            return;
        }

        var now = clockMs();
        if (phase != Phase.Open && world.QuestionText is { } question)
        {
            // The only yes/no here warns that rewards over the cap are lost; never accept that.
            world.AnswerYesNo(false);
            Fail(HandInFailure.Question, question);
            return;
        }

        switch (phase)
        {
            case Phase.Open:
                UpdateOpen();
                break;
            case Phase.Tab:
                if (Due(now))
                {
                    world.SelectTab(tab);
                    Next(Phase.Pick, now);
                }

                break;
            case Phase.Pick:
                UpdatePick(now);
                break;
            case Phase.Trade:
                UpdateTrade(now);
                break;
        }
    }

    private void UpdateOpen()
    {
        if (world.ShopOpen)
        {
            talk?.Abort();
            talk = null;
            Next(Phase.Tab, clockMs());
            return;
        }

        if (talk is null)
        {
            talk = open();
            talk.Start();
        }

        talk.Update();
        if (talk.Finished && !world.ShopOpen)
        {
            Fail(HandInFailure.Open, talk.Detail);
        }
    }

    private void UpdatePick(long now)
    {
        if (!world.ShopOpen)
        {
            Fail(HandInFailure.Open, null);
            return;
        }

        if (done())
        {
            Finish();
            return;
        }

        while (source < sources.Count && sources[source].Valid() == 0)
        {
            source++;
        }

        if (source >= sources.Count)
        {
            Finish();
            return;
        }

        if (now - phaseStarted < StepMs)
        {
            return;
        }

        var collectable = sources[source].Collectable;
        var row = world.Rows.FirstOrDefault(entry => entry.Item == collectable);
        if (row.Item == 0)
        {
            // The list fills a moment after a tab change.
            if (now - phaseStarted > RowWaitMs)
            {
                Fail(HandInFailure.NoRow, null);
            }

            return;
        }

        world.SelectRow(row.AgentIndex);
        Next(Phase.Trade, now);
    }

    private void UpdateTrade(long now)
    {
        var valid = sources[source].Valid();
        if (done() || valid == 0)
        {
            Next(Phase.Pick, now);
            return;
        }

        if (lastAction == long.MinValue)
        {
            if (now - phaseStarted < StepMs)
            {
                return;
            }

            validBeforeTrade = valid;
            lastAction = now;
            world.TradeBest();
            return;
        }

        if (valid < validBeforeTrade)
        {
            lastAction = long.MinValue;
            phaseStarted = now;
        }
        else if (now - lastAction > TradeTimeoutMs)
        {
            Fail(HandInFailure.Stuck, null);
        }
    }

    public void Abort()
    {
        talk?.Abort();
        talk = null;
        if (world.ShopOpen)
        {
            world.Close();
        }

        phase = Phase.Done;
    }

    private void Finish() => Abort();

    private bool Due(long now)
    {
        if (lastAction != long.MinValue && now - lastAction < StepMs)
        {
            return false;
        }

        lastAction = now;
        return true;
    }

    private void Next(Phase next, long now)
    {
        phase = next;
        phaseStarted = now;
        lastAction = long.MinValue;
    }

    private void Fail(HandInFailure failure, string? detail)
    {
        Abort();
        Failure = failure;
        Detail = detail;
    }
}
