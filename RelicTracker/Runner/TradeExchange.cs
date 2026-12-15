namespace RelicTracker.Runner;

public interface ITradeWorld
{
    string? StartTravel();
    bool Travelling { get; }
    string? TravelError { get; }
    bool Interact();
    bool ShopOpen { get; }
    bool SelectRow(uint item, int amount);
    uint? DialogItem { get; }
    void ConfirmDialog();
    void CancelDialog();
    string? QuestionText { get; }
    bool TakeHandIn();
    void ReleaseHandIn();
    void CloseShop();
    void StopTravel();
    IReadOnlyList<string>? ListEntries { get; }
    bool SelectListEntry(int index);
    void AnswerYesNo(bool yes);
    string? UpgradeFrom { get; }
    void ConfirmUpgrade();
    bool Talking { get; }
    void SkipTalk();
}

public enum TradeFailure
{
    None,
    Travel,
    NoNpc,
    NoMenuEntry,
    NoShopRow,
    WrongItem,
    Question,
    NoHandIn,
    HandInTimedOut,
}

// One exchange at an NPC's shop: walk there, talk, pick the shop, pick the row, check the dialog, hand in.
public sealed class TradeExchange(
    ITradeWorld world, Func<long> clockMs, Func<string, bool> isMenuEntry, uint item, Func<bool> received, Func<int>? amount = null, Func<string, bool>? isHarmless = null)
    : PhasedRun<TradeExchange.Phase, TradeFailure>(clockMs, RetryMs, Phase.Done)
{
    private const int MaxPerExchange = 99;

    private const long TravelTimeoutMs = 10 * 60_000;
    private const long StepTimeoutMs = 15_000;
    private const long HandInTimeoutMs = 30_000;
    private const long RetryMs = 3_000;
    private const long SkipTalkMs = 500;
    private const long TakeHandInMs = 10_000;

    public enum Phase { Travel, Talk, Menu, Shop, Dialog, HandIn, Close, Done }

    private bool travelStarted;
    private long? talkSkippedAt;
    private bool holdsHandIn;
    private int roundAmount;

    public override void Update()
    {
        if (Finished)
        {
            return;
        }

        var elapsed = Now - PhaseStarted;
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
                // The game skips the menu when the NPC has only one thing to offer.
                if (world.ShopOpen)
                {
                    Next(Phase.Shop);
                }
                else if (world.ListEntries is not null)
                {
                    Next(Phase.Menu);
                }
                else if (elapsed > StepTimeoutMs)
                {
                    Fail(TradeFailure.NoNpc, null);
                }
                else if (!SkipTalk() && Due())
                {
                    world.Interact();
                }

                break;
            case Phase.Menu:
                if (world.ShopOpen)
                {
                    Next(Phase.Shop);
                }
                else if (elapsed > StepTimeoutMs)
                {
                    Fail(TradeFailure.NoMenuEntry, null);
                }
                else if (world.ListEntries is { } entries && Due())
                {
                    var index = -1;
                    for (var entry = 0; entry < entries.Count && index < 0; entry++)
                    {
                        index = isMenuEntry(entries[entry].Trim()) ? entry : -1;
                    }

                    if (index < 0 || !world.SelectListEntry(index))
                    {
                        Fail(TradeFailure.NoMenuEntry, null);
                    }
                }
                else if (world.ListEntries is null)
                {
                    SkipTalk();
                }

                break;
            case Phase.Shop:
                // Another plugin can confirm the dialog before we see it; picking the row again would pay twice.
                if (roundAmount > 0 && Settled())
                {
                    break;
                }

                if (world.DialogItem is not null)
                {
                    Next(Phase.Dialog);
                }
                else if (roundAmount > 0 && world.QuestionText is not null)
                {
                    Next(Phase.HandIn);
                }
                else if (elapsed > StepTimeoutMs)
                {
                    Fail(TradeFailure.NoShopRow, null);
                }
                else if (world.ShopOpen && Due())
                {
                    if (!holdsHandIn && !(holdsHandIn = world.TakeHandIn()))
                    {
                        if (elapsed > TakeHandInMs)
                        {
                            Fail(TradeFailure.NoHandIn, null);
                        }

                        break;
                    }

                    roundAmount = Math.Max(1, amount?.Invoke() ?? 1);
                    if (!world.SelectRow(item, Math.Min(roundAmount, MaxPerExchange)))
                    {
                        Fail(TradeFailure.NoShopRow, null);
                    }
                }

                break;
            case Phase.Dialog:
                if (world.DialogItem is not { } shown)
                {
                    Next(Phase.HandIn);
                    break;
                }

                if (shown != item)
                {
                    world.CancelDialog();
                    Fail(TradeFailure.WrongItem, shown.ToString());
                    break;
                }

                world.ConfirmDialog();
                Next(Phase.HandIn);
                break;
            case Phase.HandIn:
                if (Settled())
                {
                    break;
                }

                if (world.QuestionText is { } question && isHarmless?.Invoke(question) != true)
                {
                    Fail(TradeFailure.Question, question);
                }
                else if (elapsed > HandInTimeoutMs)
                {
                    Fail(TradeFailure.HandInTimedOut, null);
                }
                else if (world.QuestionText is not null && Due())
                {
                    world.AnswerYesNo(true);
                }

                break;
            case Phase.Close:
                if (!world.ShopOpen || elapsed > StepTimeoutMs)
                {
                    Next(Phase.Done);
                }
                else if (Due())
                {
                    world.CloseShop();
                }

                break;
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

    private bool Settled()
    {
        if (received() || amount is not null && world.DialogItem is null && amount() <= 0)
        {
            Release();
            Next(Phase.Close);
            return true;
        }

        if (amount is null || world.DialogItem is not null || amount() >= roundAmount)
        {
            return false;
        }

        Release();
        roundAmount = 0;
        Next(Phase.Shop);
        return true;
    }

    // Talan greets you before his shop opens, and TextAdvance isn't ours until the hand-in.
    private bool SkipTalk()
    {
        if (!world.Talking)
        {
            return false;
        }

        if (talkSkippedAt is null || Now - talkSkippedAt >= SkipTalkMs)
        {
            talkSkippedAt = Now;
            world.SkipTalk();
        }

        return true;
    }

    private void Fail(TradeFailure failure, string? detail)
    {
        Release();
        Failure = failure;
        Detail = detail;
        CurrentPhase = Phase.Done;
    }

    private void Release()
    {
        if (holdsHandIn)
        {
            holdsHandIn = false;
            world.ReleaseHandIn();
        }
    }
}
