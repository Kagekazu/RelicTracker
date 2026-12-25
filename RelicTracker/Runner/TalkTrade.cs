namespace RelicTracker.Runner;

public sealed class TalkTrade(
    ITradeWorld world,
    Func<long> clockMs,
    Func<string, bool> isMenuEntry,
    string weaponName,
    Func<string, bool>? isExpectedQuestion,
    Func<bool> received,
    uint upgradeWeapon = 0,
    Func<string?>? window = null,
    uint menuHandler = 0,
    string weaponLine = "",
    Func<string, bool>? isSceneQuestion = null,
    Func<int>? progress = null)
    : PhasedRun<TalkTrade.Phase, TradeFailure>(clockMs, RetryMs, Phase.Done)
{
    private const long TravelTimeoutMs = 10 * 60_000;
    private const long StepTimeoutMs = 15_000;
    private const long ConverseTimeoutMs = 90_000;
    private const long RetryMs = 3_000;
    private const long UnknownListMs = 1_500;
    private const long QuietMs = 500;
    private const long WindowMs = 500;
    private const long FinishTimeoutMs = 10_000;
    private const long SkipTalkMs = 500;
    private const long FillMs = 300;

    public enum Phase { Travel, Talk, Converse, Finish, Done }

    private long lastPick;
    private long lastWindow = long.MinValue;
    private bool travelStarted;
    private long? talkSkippedAt;
    private long? filledAt;
    private string? lastAnswered;
    private readonly HashSet<string> pickedMenus = [];
    private bool pickedWeapon;
    private int upgradesConfirmed;
    private long? quietSince;
    private long sceneSeen;
    private int lastProgress;

    public override void Update()
    {
        if (Finished)
        {
            return;
        }

        var now = Now;
        if (world.InCutscene)
        {
            sceneSeen = now;
        }

        var elapsed = now - (CurrentPhase is Phase.Converse or Phase.Finish ? Math.Max(PhaseStarted, sceneSeen) : PhaseStarted);
        switch (CurrentPhase)
        {
            case Phase.Travel:
                if (progress is not null && !travelStarted && world.ListEntries is not null)
                {
                    Next(Phase.Converse);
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
                    if (world.TravelError is { } error)
                    {
                        Fail(TradeFailure.Travel, error);
                    }
                    else
                    {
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
                if (world.ListEntries is not null || world.QuestionText is not null || world.RequestOpen)
                {
                    Next(Phase.Converse);
                }
                else if (elapsed > StepTimeoutMs)
                {
                    Fail(TradeFailure.NoNpc, null);
                }
                else if (!SkipTalk(now) && Due())
                {
                    world.Interact();
                }

                break;
            case Phase.Converse:
                Converse(now, elapsed);
                break;
            case Phase.Finish:
                // The NPC can keep talking after the item arrives; stopping then leaves the window open.
                quietSince = Answer(isSceneQuestion) == true || SkipTalk(now) || world.InCutscene ? null : quietSince ?? now;
                if (now - quietSince >= QuietMs || elapsed > FinishTimeoutMs)
                {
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

        if (progress?.Invoke() is { } reached && reached != lastProgress)
        {
            lastProgress = reached;
            PhaseStarted = now;
        }

        // Novus and Zeta show the new weapon's stats instead of a yes/no; a Paladin's second window is the shield's.
        if (upgradeWeapon != 0 && pickedWeapon && world.UpgradeFrom is var from and not 0 && (upgradesConfirmed > 0 || from == upgradeWeapon))
        {
            if (Due())
            {
                world.ConfirmUpgrade();
                upgradesConfirmed++;
            }

            return;
        }

        if (world.RequestOpen)
        {
            if (filledAt is null || now - filledAt >= FillMs)
            {
                filledAt = now;
                if (world.FillRequest() is var missing and not 0)
                {
                    Fail(TradeFailure.MissingItem, missing.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    return;
                }
            }

            if (elapsed > ConverseTimeoutMs)
            {
                Fail(TradeFailure.HandInTimedOut, null);
            }

            return;
        }

        var question = world.QuestionText;
        if (Answer(question => isExpectedQuestion?.Invoke(question) == true || isSceneQuestion?.Invoke(question) == true) is { } known)
        {
            if (!known)
            {
                Fail(TradeFailure.Question, question);
            }

            return;
        }

        if (world.ListEntries is { } entries && Due())
        {
            // Menus can follow each other (G'jusana: exchange, then a category), so each matching entry is picked once.
            var weapon = pickedWeapon || weaponName.Length == 0 ? -1 : IndexOf(entries, entry => ScriptMatch.Same(weaponLine, entry) || entry.Contains(weaponName, StringComparison.OrdinalIgnoreCase));
            var handler = menuHandler == 0 ? -1 : world.MenuRow(menuHandler);
            var menu = handler >= 0 && handler < entries.Count && !pickedMenus.Contains(entries[handler].Trim()) ? handler : IndexOf(entries, entry => !pickedMenus.Contains(entry) && isMenuEntry(entry));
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
        else if (!SkipTalk(now) && window is not null && world.ListEntries is null && question is null && (lastWindow == long.MinValue || now - lastWindow >= WindowMs))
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

    private bool? Answer(Func<string, bool>? isKnown)
    {
        var question = world.QuestionText;
        // The answered yes/no can stay on screen for a few frames after the click.
        if (question is null || question != lastAnswered)
        {
            lastAnswered = null;
        }

        if (question is null || lastAnswered is not null)
        {
            return null;
        }

        if (isKnown?.Invoke(question) != true)
        {
            return false;
        }

        world.AnswerYesNo(true);
        lastAnswered = question;
        return true;
    }

    public override void Abort()
    {
        if (CurrentPhase == Phase.Travel && travelStarted)
        {
            world.StopTravel();
        }

        CurrentPhase = Phase.Done;
    }

    private bool SkipTalk(long now)
    {
        if (!world.Talking)
        {
            return false;
        }

        if (talkSkippedAt is null || now - talkSkippedAt >= SkipTalkMs)
        {
            talkSkippedAt = now;
            world.SkipTalk();
        }

        return true;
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
        Failure = failure;
        Detail = detail;
        CurrentPhase = Phase.Done;
    }
}
