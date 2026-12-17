namespace RelicTracker.Runner;

// An NPC's scripted upgrade: walk there and talk, then answer each window as it appears: the menu entry,
// the relic, the expected yes/no. Any other question stops the run without answering it.
// TextAdvance is held throughout to click through the talk and fill the hand-in window.
public sealed class TalkTrade(
    ITradeWorld world,
    Func<long> clockMs,
    Func<string, bool> isMenuEntry,
    string weaponName,
    Func<string, bool>? isExpectedQuestion,
    Func<bool> received,
    bool confirmUpgrade = false,
    Func<string?>? window = null)
    : PhasedRun<TalkTrade.Phase, TradeFailure>(clockMs, RetryMs, Phase.Done)
{
    private const long TravelTimeoutMs = 10 * 60_000;
    private const long StepTimeoutMs = 15_000;
    private const long TakeHandInMs = 10_000;
    private const long ConverseTimeoutMs = 90_000;
    private const long RetryMs = 3_000;
    private const long UnknownListMs = 1_500;
    private const long QuietMs = 500;
    private const long WindowMs = 500;
    private const long FinishTimeoutMs = 10_000;

    public enum Phase { Travel, Talk, Converse, Finish, Done }

    private long lastPick;
    private long lastWindow = long.MinValue;
    private bool travelStarted;
    private long? arrivedAt;
    private bool holdsTalk;
    private bool answered;
    private readonly HashSet<string> pickedMenus = [];
    private bool pickedWeapon;
    private int upgradesConfirmed;
    private long? quietSince;

    public override void Update()
    {
        if (Finished)
        {
            return;
        }

        var now = Now;
        var elapsed = now - PhaseStarted;
        switch (CurrentPhase)
        {
            case Phase.Travel:
                if (!travelStarted)
                {
                    travelStarted = true;
                    if (world.StartTravel() is { } error)
                    {
                        Fail(TradeFailure.Travel, error);
                    }
                }
                else if (!world.Travelling)
                {
                    if (world.TravelError is { } error)
                    {
                        Fail(TradeFailure.Travel, error);
                    }
                    // MappingTheRealm pauses TextAdvance on the way and can let go of it a moment after arriving.
                    else if (!world.TakeHandIn())
                    {
                        arrivedAt ??= now;
                        if (now - arrivedAt > TakeHandInMs)
                        {
                            Fail(TradeFailure.NoHandIn, null);
                        }
                    }
                    else
                    {
                        holdsTalk = true;
                        Next(Phase.Talk);
                    }
                }
                else if (elapsed > TravelTimeoutMs)
                {
                    world.StopTravel();
                    Fail(TradeFailure.Travel, null);
                }

                break;
            case Phase.Talk:
                if (world.ListEntries is not null || world.QuestionText is not null)
                {
                    Next(Phase.Converse);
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
            case Phase.Converse:
                Converse(now, elapsed);
                break;
            case Phase.Finish:
                // The NPC can keep talking after the item arrives; letting go of TextAdvance then leaves the window open.
                quietSince = world.Talking ? null : quietSince ?? now;
                if (now - quietSince >= QuietMs || elapsed > FinishTimeoutMs)
                {
                    Release();
                    Next(Phase.Done);
                }

                break;
        }
    }

    private void Converse(long now, long elapsed)
    {
        if (received())
        {
            Next(Phase.Finish);
            return;
        }

        // Novus and Zeta show the new weapon's stats instead of a yes/no. The first window names our weapon;
        // a Paladin's second one is the shield's.
        if (confirmUpgrade && pickedWeapon && world.UpgradeFrom is { } from
            && (upgradesConfirmed > 0 || from.Contains(weaponName, StringComparison.OrdinalIgnoreCase)))
        {
            if (Due())
            {
                world.ConfirmUpgrade();
                upgradesConfirmed++;
            }

            return;
        }

        var question = world.QuestionText;
        // The answered yes/no can stay on screen for a few frames after the click.
        if (answered && question is null)
        {
            answered = false;
        }

        if (question is not null && !answered)
        {
            if (isExpectedQuestion is null || !isExpectedQuestion(question))
            {
                Fail(TradeFailure.Question, question);
                return;
            }

            world.AnswerYesNo(true);
            answered = true;
            return;
        }

        if (world.ListEntries is { } entries && Due())
        {
            // Menus can follow each other (G'jusana: exchange, then a category), so each matching entry is picked once.
            var weapon = pickedWeapon || weaponName.Length == 0 ? -1 : IndexOf(entries, entry => entry.Contains(weaponName, StringComparison.OrdinalIgnoreCase));
            var menu = IndexOf(entries, entry => !pickedMenus.Contains(entry) && isMenuEntry(entry));
            if (weapon >= 0 && world.SelectListEntry(weapon))
            {
                pickedWeapon = true;
                lastPick = now;
            }
            else if (menu >= 0 && world.SelectListEntry(menu))
            {
                pickedMenus.Add(entries[menu].Trim());
                lastPick = now;
            }
            else if (now - lastPick > UnknownListMs)
            {
                var pickedMenu = pickedMenus.Count > 0;
                Fail(pickedMenu ? TradeFailure.NoShopRow : TradeFailure.NoMenuEntry, pickedMenu ? weaponName : null);
                return;
            }
        }
        else if (window is not null && world.ListEntries is null && question is null && (lastWindow == long.MinValue || now - lastWindow >= WindowMs))
        {
            lastWindow = now;
            if (window() is { } missing)
            {
                Fail(TradeFailure.NoShopRow, missing);
                return;
            }
        }

        if (elapsed > ConverseTimeoutMs)
        {
            Fail(TradeFailure.HandInTimedOut, null);
        }
    }

    public override void Abort()
    {
        if (CurrentPhase == Phase.Travel && travelStarted)
        {
            world.StopTravel();
        }

        Release();
        CurrentPhase = Phase.Done;
    }

    private void Release()
    {
        if (holdsTalk)
        {
            holdsTalk = false;
            world.ReleaseHandIn();
        }
    }

    private static int IndexOf(IReadOnlyList<string> entries, Func<string, bool> match)
    {
        for (var index = 0; index < entries.Count; index++)
        {
            if (match(entries[index].Trim()))
            {
                return index;
            }
        }

        return -1;
    }

    protected override void Next(Phase next)
    {
        base.Next(next);
        lastPick = PhaseStarted;
    }

    private void Fail(TradeFailure failure, string? detail)
    {
        Release();
        Failure = failure;
        Detail = detail;
        CurrentPhase = Phase.Done;
    }
}
