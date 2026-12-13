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
    ITradeWorld world, Func<long> clockMs, Func<string, bool> isMenuEntry, uint item, Func<bool> received, Func<int>? amount = null, Func<string, bool>? isHarmless = null) : IRun
{
    private const int MaxPerExchange = 99;

    private const long TravelTimeoutMs = 10 * 60_000;
    private const long StepTimeoutMs = 15_000;
    private const long HandInTimeoutMs = 30_000;
    private const long RetryMs = 3_000;

    private enum Phase { Travel, Talk, Menu, Shop, Dialog, HandIn, Done }

    private Phase phase = Phase.Travel;
    private long phaseStarted;
    private bool travelStarted;
    private bool holdsHandIn;
    private long lastAction = long.MinValue;
    private int roundAmount;

    public bool Finished => phase == Phase.Done;

    public TradeFailure Failure { get; private set; }

    public string? Detail { get; private set; }

    public void Start()
    {
        phaseStarted = clockMs();
    }

    public void Update()
    {
        if (Finished)
        {
            return;
        }

        var elapsed = clockMs() - phaseStarted;
        switch (phase)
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
                else if (Due())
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

                break;
            case Phase.Shop:
                if (world.DialogItem is not null)
                {
                    Next(Phase.Dialog);
                }
                else if (elapsed > StepTimeoutMs)
                {
                    Fail(TradeFailure.NoShopRow, null);
                }
                else if (world.ShopOpen && Due())
                {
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
                    if (elapsed > StepTimeoutMs)
                    {
                        Fail(TradeFailure.WrongItem, null);
                    }

                    break;
                }

                if (shown != item)
                {
                    world.CancelDialog();
                    Fail(TradeFailure.WrongItem, shown.ToString());
                    break;
                }

                if (!world.TakeHandIn())
                {
                    world.CancelDialog();
                    Fail(TradeFailure.NoHandIn, null);
                    break;
                }

                holdsHandIn = true;
                world.ConfirmDialog();
                Next(Phase.HandIn);
                break;
            case Phase.HandIn:
                if (received() || amount is not null && world.DialogItem is null && amount() <= 0)
                {
                    Release();
                    world.CloseShop();
                    Next(Phase.Done);
                }
                else if (amount is not null && world.DialogItem is null && amount() < roundAmount)
                {
                    Release();
                    Next(Phase.Shop);
                }
                else if (world.QuestionText is { } question && isHarmless?.Invoke(question) != true)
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

    private void Release()
    {
        if (holdsHandIn)
        {
            holdsHandIn = false;
            world.ReleaseHandIn();
        }
    }
}
