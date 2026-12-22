namespace RelicTracker.Runner.Retainers;

public readonly record struct RetainerRequest(uint Item, bool Hq, uint Target);

public readonly record struct RetainerStock(ulong Retainer, uint Item, bool Hq, uint Quantity);

public enum RestockFailure { None, Travel, NoBell, Window, NotReceived }

public interface IRetainerWorld
{
    bool BellInReach { get; }
    bool WalkToRoomBell();
    string? StartTravel();
    bool Travelling { get; }
    string? TravelError { get; }
    void StopTravel();
    IReadOnlyList<RetainerStock> Stock { get; }
    uint InBags(uint item, bool hq);
    void Hold();
    void Release();
    bool AtBell { get; }
    void Interact();
    void SkipTalk();
    bool ListOpen { get; }
    void SelectRetainer(ulong retainer);
    void CloseList();
    bool MenuOpen { get; }
    void ChooseItems();
    void ChooseQuit();
    bool InventoryOpen { get; }
    void CloseInventory();
    uint Held(uint item, bool hq);
    uint OpenStack(uint item, bool hq);
    bool ItemMenuOpen { get; }
    void ChooseRetrieve();
    bool AmountOpen { get; }
    void EnterAmount(uint amount);
}

public sealed class RetainerRestock(IRetainerWorld world, Func<long> clockMs, IReadOnlyList<RetainerRequest> requests) : IRun
{
    private const long TravelTimeoutMs = 10 * 60_000;
    private const long RoomWalkMs = 20_000;
    private const long StepTimeoutMs = 15_000;
    private const long BellRetryMs = 3_000;
    private const long RetryMs = 500;
    private const long ArrivalMs = 3_000;

    private enum Phase { Travel, Bell, List, Items, Leave, Exit, Done }

    private readonly HashSet<ulong> visited = [];
    private IReadOnlyList<RetainerStock> stock = [];
    private Phase phase = Phase.Travel;
    private long phaseStarted;
    private long nextAction;
    private bool travelStarted;
    private bool inRoom;
    private ulong current;
    private RetainerRequest? taking;
    private uint takingFrom;
    private uint stack;
    private bool retrieveChosen;
    private bool amountSent;

    public bool Finished => phase == Phase.Done;

    public RestockFailure Failure { get; private set; }

    public string? Detail { get; private set; }

    public void Start()
    {
        stock = world.Stock;
        phaseStarted = clockMs();
    }

    public void Update()
    {
        if (Finished)
        {
            return;
        }

        var now = clockMs();
        var late = now - phaseStarted > (phase == Phase.Travel ? TravelTimeoutMs : StepTimeoutMs);
        if (phase != Phase.Travel)
        {
            world.SkipTalk();
        }

        switch (phase)
        {
            case Phase.Travel:
                Travel(late);
                break;
            case Phase.Bell:
                if (world.AtBell)
                {
                    Next(Phase.List);
                }
                else if (late && inRoom)
                {
                    world.Release();
                    Next(Phase.Travel);
                    TravelElsewhere();
                }
                else if (late)
                {
                    Fail(RestockFailure.NoBell);
                }
                else if (Due(now, BellRetryMs))
                {
                    world.Interact();
                }

                break;
            case Phase.List:
                if (current != 0 && world.MenuOpen)
                {
                    visited.Add(current);
                    Next(Phase.Items);
                }
                else if (late)
                {
                    Fail(RestockFailure.Window);
                }
                else if (world.ListOpen && Due(now, RetryMs))
                {
                    current = BestRetainer();
                    if (current == 0)
                    {
                        Next(Phase.Exit);
                    }
                    else
                    {
                        world.SelectRetainer(current);
                    }
                }

                break;
            case Phase.Items:
                TakeItems(now, late);
                break;
            case Phase.Leave:
                if (world.ListOpen)
                {
                    current = 0;
                    Next(Phase.List);
                }
                else if (late)
                {
                    Fail(RestockFailure.Window);
                }
                else if (Due(now, RetryMs))
                {
                    StepBack();
                }

                break;
            case Phase.Exit:
                if (!world.AtBell || late)
                {
                    Finish();
                }
                else if (Due(now, RetryMs))
                {
                    StepBack();
                }

                break;
        }
    }

    // Keep updating afterwards: the windows close one by one.
    public void Leave()
    {
        if (Finished || phase == Phase.Exit)
        {
            return;
        }

        if (phase == Phase.Travel && travelStarted)
        {
            world.StopTravel();
        }

        Next(Phase.Exit);
    }

    public void Abort()
    {
        if (!Finished)
        {
            Leave();
            Finish();
        }
    }

    private void Travel(bool late)
    {
        if (world.AtBell)
        {
            Arrive(Phase.List);
        }
        else if (!travelStarted)
        {
            travelStarted = true;
            if (world.BellInReach)
            {
                inRoom = true;
                Arrive(Phase.Bell);
            }
            else if (world.WalkToRoomBell())
            {
                inRoom = true;
            }
            else
            {
                TravelElsewhere();
            }
        }
        else if (inRoom && (clockMs() - phaseStarted > RoomWalkMs || (!world.Travelling && world.TravelError is not null)))
        {
            world.StopTravel();
            Next(Phase.Travel);
            TravelElsewhere();
        }
        else if (!world.Travelling)
        {
            if (world.TravelError is { } error)
            {
                Fail(RestockFailure.Travel, error);
            }
            else
            {
                Arrive(Phase.Bell);
            }
        }
        else if (late)
        {
            world.StopTravel();
            Fail(RestockFailure.Travel);
        }
    }

    private void TravelElsewhere()
    {
        inRoom = false;
        if (world.StartTravel() is { } error)
        {
            Fail(RestockFailure.Travel, error);
        }
    }

    private void TakeItems(long now, bool late)
    {
        if (taking is { } arriving && world.InBags(arriving.Item, arriving.Hq) > takingFrom)
        {
            taking = null;
            phaseStarted = now;
            nextAction = now + RetryMs;
            return;
        }

        if (late)
        {
            Fail(world.InventoryOpen ? RestockFailure.NotReceived : RestockFailure.Window);
            return;
        }

        if (!world.InventoryOpen)
        {
            if (world.MenuOpen && Due(now, RetryMs))
            {
                world.ChooseItems();
            }

            return;
        }

        if (taking is not null && !retrieveChosen && world.ItemMenuOpen)
        {
            retrieveChosen = true;
            nextAction = now + ArrivalMs;
            world.ChooseRetrieve();
            return;
        }

        if (taking is { } open && world.AmountOpen)
        {
            if (!amountSent)
            {
                amountSent = true;
                nextAction = now + ArrivalMs;
                world.EnterAmount(Math.Min(Short(open), stack));
            }

            return;
        }

        if (now < nextAction)
        {
            return;
        }

        var next = requests.FirstOrDefault(request => Short(request) > 0 && world.Held(request.Item, request.Hq) > 0);
        if (next.Item == 0)
        {
            taking = null;
            Next(Phase.Leave);
            return;
        }

        taking = next;
        takingFrom = world.InBags(next.Item, next.Hq);
        retrieveChosen = amountSent = false;
        stack = world.OpenStack(next.Item, next.Hq);
        nextAction = now + ArrivalMs;
    }

    private ulong BestRetainer() =>
        stock.Where(entry => !visited.Contains(entry.Retainer))
            .GroupBy(entry => entry.Retainer)
            .Select(group => (Retainer: group.Key, Covers: requests.Sum(request => Math.Min(
                Short(request),
                group.Where(entry => entry.Item == request.Item && (entry.Hq || !request.Hq)).Sum(entry => entry.Quantity)))))
            .Where(candidate => candidate.Covers > 0)
            .OrderByDescending(candidate => candidate.Covers)
            .FirstOrDefault().Retainer;

    private uint Short(RetainerRequest request)
    {
        var have = world.InBags(request.Item, request.Hq);
        return request.Target > have ? request.Target - have : 0;
    }

    private void StepBack()
    {
        if (world.InventoryOpen)
        {
            world.CloseInventory();
        }
        else if (world.MenuOpen)
        {
            world.ChooseQuit();
        }
        else if (world.ListOpen)
        {
            world.CloseList();
        }
    }

    private bool Due(long now, long interval)
    {
        if (now < nextAction)
        {
            return false;
        }

        nextAction = now + interval;
        return true;
    }

    private void Arrive(Phase next)
    {
        world.Hold();
        Next(next);
    }

    private void Next(Phase next)
    {
        phase = next;
        phaseStarted = clockMs();
        nextAction = 0;
    }

    private void Fail(RestockFailure failure, string? detail = null)
    {
        Failure = failure;
        Detail = detail;
        if (world.AtBell)
        {
            Next(Phase.Exit);
        }
        else
        {
            Finish();
        }
    }

    private void Finish()
    {
        world.Release();
        phase = Phase.Done;
    }
}
