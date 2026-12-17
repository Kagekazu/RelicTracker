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
public sealed class CollectableHandIn(ICollectablesWorld world, Func<long> clockMs, Func<TalkTrade> open, int tab, IReadOnlyList<HandInSource> sources, Func<bool> done)
    : PhasedRun<CollectableHandIn.Phase, HandInFailure>(clockMs, RetryMs, Phase.Done)
{
    private const long StepMs = 500;
    private const long RetryMs = 1_500;
    private const long TradeTimeoutMs = 10_000;
    private const long RowWaitMs = 6_000;

    public enum Phase { Open, Tab, Pick, Trade, Done }

    private int source;
    private uint validBeforeTrade;
    private TalkTrade? talk;

    public override void Start()
    {
        CurrentPhase = done() || !sources.Any(entry => entry.Valid() > 0) ? Phase.Done : Phase.Open;
        PhaseStarted = Now;
    }

    public override void Update()
    {
        if (Finished)
        {
            return;
        }

        var now = Now;
        if (CurrentPhase != Phase.Open && world.QuestionText is { } question)
        {
            // The only yes/no here warns that rewards over the cap are lost; never accept that.
            world.AnswerYesNo(false);
            Fail(HandInFailure.Question, question);
            return;
        }

        switch (CurrentPhase)
        {
            case Phase.Open:
                UpdateOpen();
                break;
            case Phase.Tab:
                if (Due())
                {
                    world.SelectTab(tab);
                    Next(Phase.Pick);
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
            Next(Phase.Tab);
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

        if (now - PhaseStarted < StepMs)
        {
            return;
        }

        var collectable = sources[source].Collectable;
        var row = world.Rows.FirstOrDefault(entry => entry.Item == collectable);
        if (row.Item == 0)
        {
            // The list fills a moment after a tab change.
            if (now - PhaseStarted > RowWaitMs)
            {
                Fail(HandInFailure.NoRow, null);
            }

            return;
        }

        world.SelectRow(row.AgentIndex);
        Next(Phase.Trade);
    }

    private void UpdateTrade(long now)
    {
        var valid = sources[source].Valid();
        if (done() || valid == 0)
        {
            Next(Phase.Pick);
            return;
        }

        if (LastAction == long.MinValue)
        {
            if (now - PhaseStarted < StepMs)
            {
                return;
            }

            validBeforeTrade = valid;
            LastAction = now;
            world.TradeBest();
            return;
        }

        if (valid < validBeforeTrade)
        {
            LastAction = long.MinValue;
            PhaseStarted = now;
        }
        else if (now - LastAction > TradeTimeoutMs)
        {
            Fail(HandInFailure.Stuck, null);
        }
    }

    public override void Abort()
    {
        talk?.Abort();
        talk = null;
        if (world.ShopOpen)
        {
            world.Close();
        }

        CurrentPhase = Phase.Done;
    }

    private void Finish() => Abort();

    private void Fail(HandInFailure failure, string? detail)
    {
        Abort();
        Failure = failure;
        Detail = detail;
    }
}
