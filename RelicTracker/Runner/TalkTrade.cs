namespace RelicTracker.Runner;

// An NPC's scripted upgrade: walk there, talk, pick the menu entry, pick the relic, answer the expected yes/no.
// Any other question stops the run without answering it. TextAdvance is held throughout to click through the talk.
public sealed class TalkTrade(
    ITradeWorld world,
    Func<long> clockMs,
    string mainOption,
    string weaponName,
    Func<string, bool>? isExpectedQuestion,
    Func<bool> received)
{
    private const long TravelTimeoutMs = 10 * 60_000;
    private const long StepTimeoutMs = 15_000;
    private const long FinishTimeoutMs = 60_000;
    private const long RetryMs = 3_000;

    private enum Phase { Travel, Talk, Menu, Choice, Confirm, Finish, Done }

    private Phase phase = Phase.Travel;
    private long phaseStarted;
    private long lastAction = long.MinValue;
    private bool travelStarted;
    private bool holdsTalk;
    private bool answered;

    public bool Finished => phase == Phase.Done;

    public TradeFailure Failure { get; private set; }

    public string? Detail { get; private set; }

    public void Start() => phaseStarted = clockMs();

    public void Update()
    {
        if (Finished)
        {
            return;
        }

        var elapsed = clockMs() - phaseStarted;
        var question = world.QuestionText;
        // The answered yes/no can stay on screen for a few frames after the click.
        if (answered && question is null)
        {
            answered = false;
        }

        if (phase is not (Phase.Travel or Phase.Confirm) && question is not null && !answered)
        {
            Fail(TradeFailure.Question, question);
            return;
        }

        switch (phase)
        {
            case Phase.Travel:
                if (world.NearNpc && !world.Travelling)
                {
                    if (!world.TakeHandIn())
                    {
                        Fail(TradeFailure.NoHandIn, null);
                        break;
                    }

                    holdsTalk = true;
                    Next(Phase.Talk);
                }
                else if (!travelStarted)
                {
                    travelStarted = true;
                    if (world.StartTravel() is { } error)
                    {
                        Fail(TradeFailure.Travel, error);
                    }
                }
                else if (!world.Travelling)
                {
                    Fail(TradeFailure.Travel, world.TravelError);
                }
                else if (elapsed > TravelTimeoutMs)
                {
                    world.StopTravel();
                    Fail(TradeFailure.Travel, null);
                }

                break;
            case Phase.Talk:
                if (world.ListEntries is not null)
                {
                    Next(Phase.Menu);
                }
                else if (elapsed > StepTimeoutMs)
                {
                    Fail(TradeFailure.NoNpc, null);
                }
                else if (Due())
                {
                    world.Interact();
                }

                break;
            case Phase.Menu:
                // The game skips the NPC's menu when there is only one thing to offer.
                if (Pick(weaponName, contains: true))
                {
                    Next(isExpectedQuestion is null ? Phase.Finish : Phase.Confirm);
                }
                else if (world.ListEntries is { } entries && Due())
                {
                    var index = IndexOf(entries, mainOption, contains: false);
                    if (index < 0)
                    {
                        Fail(TradeFailure.NoMenuEntry, mainOption);
                        break;
                    }

                    world.SelectListEntry(index);
                    Next(Phase.Choice);
                }
                else if (elapsed > StepTimeoutMs)
                {
                    Fail(TradeFailure.NoMenuEntry, mainOption);
                }

                break;
            case Phase.Choice:
                if (Pick(weaponName, contains: true))
                {
                    Next(isExpectedQuestion is null ? Phase.Finish : Phase.Confirm);
                }
                else if (world.ListEntries is { } entries && IndexOf(entries, mainOption, contains: false) < 0 && elapsed > 1_000)
                {
                    Fail(TradeFailure.NoShopRow, weaponName);
                }
                else if (elapsed > StepTimeoutMs)
                {
                    Fail(TradeFailure.NoShopRow, weaponName);
                }

                break;
            case Phase.Confirm:
                if (question is not null)
                {
                    if (!isExpectedQuestion!(question))
                    {
                        Fail(TradeFailure.Question, question);
                        break;
                    }

                    world.AnswerYesNo(true);
                    answered = true;
                    Next(Phase.Finish);
                }
                else if (elapsed > StepTimeoutMs)
                {
                    Fail(TradeFailure.HandInTimedOut, null);
                }

                break;
            case Phase.Finish:
                if (received())
                {
                    Release();
                    Next(Phase.Done);
                }
                else if (elapsed > FinishTimeoutMs)
                {
                    Fail(TradeFailure.HandInTimedOut, null);
                }

                break;
        }
    }

    public void Abort()
    {
        if (phase == Phase.Travel && travelStarted)
        {
            world.StopTravel();
        }

        Release();
        phase = Phase.Done;
    }

    private void Release()
    {
        if (holdsTalk)
        {
            holdsTalk = false;
            world.ReleaseHandIn();
        }
    }

    private bool Pick(string text, bool contains)
    {
        if (world.ListEntries is not { } entries)
        {
            return false;
        }

        var index = IndexOf(entries, text, contains);
        return index >= 0 && world.SelectListEntry(index);
    }

    private static int IndexOf(IReadOnlyList<string> entries, string text, bool contains)
    {
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index].Trim();
            if (contains ? entry.Contains(text, StringComparison.OrdinalIgnoreCase) : string.Equals(entry, text, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }

    private bool Due()
    {
        var now = clockMs();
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

    private void Fail(TradeFailure failure, string? detail)
    {
        Release();
        Failure = failure;
        Detail = detail;
        phase = Phase.Done;
    }
}
