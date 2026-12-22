using RelicTracker.Runner.Retainers;
using Xunit;

namespace RelicTracker.Tests;

public class RetainerRestockTests
{
    private const uint Ore = 5000;
    private const uint Part = 6000;
    private long now;

    private sealed class FakeBell(Dictionary<ulong, Dictionary<(uint Item, bool Hq), uint>> retainers) : IRetainerWorld
    {
        public Dictionary<(uint Item, bool Hq), uint> Bags = [];
        public List<ulong> Visits = [];
        public string? Error;
        public bool BagsFull, NoBell;
        public int Holds;
        private ulong open;
        private bool list, menu, inventory;
        private (uint Item, bool Hq)? stack;
        private bool itemMenu;

        public int Trips, Walks;
        public bool BellInReach { get; set; }
        public bool RoomBell, StuckWalk;
        public string? WalkError;
        private bool walking;

        public bool WalkToRoomBell()
        {
            Walks += RoomBell ? 1 : 0;
            return walking = RoomBell;
        }

        public string? StartTravel()
        {
            Trips++;
            (walking, NoBell) = (false, NoBell && !BellInReach);
            return null;
        }

        public bool Travelling => walking && StuckWalk;
        public string? TravelError => walking ? WalkError : Error;
        public void StopTravel() { }
        public IReadOnlyList<RetainerStock> Stock =>
            [.. retainers.SelectMany(r => r.Value.Select(s => new RetainerStock(r.Key, s.Key.Item, s.Key.Hq, s.Value)))];
        public uint InBags(uint item, bool hq) => Bags.GetValueOrDefault((item, true)) + (hq ? 0 : Bags.GetValueOrDefault((item, false)));
        public void Hold() => Holds++;
        public void Release() => Holds = 0;
        public bool AtBell => list || menu || inventory;
        public void Interact() => list = !NoBell;
        public void SkipTalk() { }
        public bool ListOpen => list;
        public void SelectRetainer(ulong retainer)
        {
            Visits.Add(retainer);
            open = retainer;
            list = false;
            menu = true;
        }

        public void CloseList() => list = false;
        public bool MenuOpen => menu;
        public void ChooseItems() => (menu, inventory) = (false, true);
        public void ChooseQuit() => (menu, list) = (false, true);
        public bool InventoryOpen => inventory;
        public void CloseInventory() => (inventory, menu, stack) = (false, true, null);
        public uint Held(uint item, bool hq) =>
            retainers[open].GetValueOrDefault((item, true)) + (hq ? 0 : retainers[open].GetValueOrDefault((item, false)));

        public uint OpenStack(uint item, bool hq)
        {
            var key = retainers[open].GetValueOrDefault((item, true)) > 0 ? (item, true) : (item, false);
            stack = key;
            itemMenu = true;
            return retainers[open].GetValueOrDefault(key);
        }

        public bool ItemMenuOpen => itemMenu;

        public void ChooseRetrieve()
        {
            itemMenu = false;
            if (retainers[open][stack!.Value] == 1)
            {
                EnterAmount(1);
            }
        }

        public bool AmountOpen => stack is not null && !itemMenu;

        public void EnterAmount(uint amount)
        {
            var key = stack!.Value;
            stack = null;
            if (!BagsFull)
            {
                retainers[open][key] -= amount;
                Bags[key] = Bags.GetValueOrDefault(key) + amount;
            }
        }

        public bool Closed => !list && !menu && !inventory;
    }

    private RetainerRestock Run(FakeBell bell, params RetainerRequest[] requests)
    {
        var restock = new RetainerRestock(bell, () => now, requests);
        restock.Start();
        for (var i = 0; i < 5_000 && !restock.Finished; i++)
        {
            now += 50;
            restock.Update();
        }

        Assert.True(restock.Finished);
        Assert.Equal(0, bell.Holds);
        return restock;
    }

    [Fact]
    public void TakesExactlyWhatIsShortAndClosesEverything()
    {
        var bell = new FakeBell(new() { [1] = new() { [(Ore, false)] = 90 } }) { Bags = { [(Ore, false)] = 4 } };
        var restock = Run(bell, new RetainerRequest(Ore, false, 10));
        Assert.Equal(RestockFailure.None, restock.Failure);
        Assert.Equal(10u, bell.InBags(Ore, false));
        Assert.True(bell.Closed);
    }

    [Theory]
    [InlineData(true, false, false, null, 0, 0)]
    [InlineData(false, false, false, null, 1, 0)]
    [InlineData(false, true, false, null, 0, 1)]
    [InlineData(false, true, true, null, 1, 1)]
    [InlineData(false, true, false, "no way there", 1, 1)]
    public void UsesABellInTheSameRoomFirst(bool inReach, bool inRoom, bool stuck, string? walkError, int trips, int walks)
    {
        var bell = new FakeBell(new() { [1] = new() { [(Ore, false)] = 90 } }) { BellInReach = inReach, RoomBell = inRoom, StuckWalk = stuck, WalkError = walkError };
        var restock = Run(bell, new RetainerRequest(Ore, false, 10));
        Assert.Equal((RestockFailure.None, trips, walks, 10u), (restock.Failure, bell.Trips, bell.Walks, bell.InBags(Ore, false)));
    }

    [Fact]
    public void TravelsWhenTheRoomsBellDoesNotOpen()
    {
        var bell = new FakeBell(new() { [1] = new() { [(Ore, false)] = 90 } }) { BellInReach = true, NoBell = true };
        var restock = Run(bell, new RetainerRequest(Ore, false, 10));
        Assert.Equal((RestockFailure.None, 1, 10u), (restock.Failure, bell.Trips, bell.InBags(Ore, false)));
    }

    [Fact]
    public void StartsWithTheRetainerThatCoversTheMostAndSkipsTheRest()
    {
        var bell = new FakeBell(new()
        {
            [1] = new() { [(Ore, false)] = 3 },
            [2] = new() { [(Ore, false)] = 20, [(Part, true)] = 1 },
            [3] = new() { [(Part, true)] = 1 },
        });
        Run(bell, new RetainerRequest(Ore, false, 10), new RetainerRequest(Part, true, 1));
        Assert.Equal([2ul], bell.Visits);
        Assert.Equal(1u, bell.InBags(Part, true));
    }

    [Fact]
    public void SplitsOneItemOverSeveralRetainers()
    {
        var bell = new FakeBell(new() { [1] = new() { [(Ore, false)] = 3 }, [2] = new() { [(Ore, false)] = 6, [(Ore, true)] = 2 } });
        Run(bell, new RetainerRequest(Ore, false, 10));
        Assert.Equal([2ul, 1ul], bell.Visits);
        Assert.Equal(10u, bell.InBags(Ore, false));
    }

    [Fact]
    public void NormalQualityNeverFillsAHighQualityRequest()
    {
        var bell = new FakeBell(new() { [1] = new() { [(Part, false)] = 5 } });
        Run(bell, new RetainerRequest(Part, true, 1));
        Assert.Empty(bell.Visits);
        Assert.Equal(0u, bell.InBags(Part, false));
    }

    [Fact]
    public void FullBagsStopTheTripAndCloseTheWindows()
    {
        var bell = new FakeBell(new() { [1] = new() { [(Ore, false)] = 5 } }) { BagsFull = true };
        Assert.Equal(RestockFailure.NotReceived, Run(bell, new RetainerRequest(Ore, false, 5)).Failure);
        Assert.True(bell.Closed);
    }

    [Fact]
    public void StoppingHalfwayClosesTheWindowsAndTakesNothingMore()
    {
        var bell = new FakeBell(new() { [1] = new() { [(Ore, false)] = 5 } });
        var restock = new RetainerRestock(bell, () => now, [new(Ore, false, 5)]);
        restock.Start();
        for (var i = 0; i < 5_000 && !restock.Finished; i++)
        {
            now += 50;
            restock.Update();
            if (bell.InventoryOpen)
            {
                restock.Leave();
            }
        }

        Assert.True(restock.Finished);
        Assert.True(bell.Closed);
        Assert.Equal(0, bell.Holds);
        Assert.Equal(0u, bell.InBags(Ore, false));
    }

    [Fact]
    public void ABellThatNeverOpensAndARouteErrorAreTold()
    {
        Assert.Equal(RestockFailure.NoBell, Run(new(new()) { NoBell = true }, new RetainerRequest(Ore, false, 5)).Failure);
        var lost = Run(new(new()) { Error = "no route" }, new RetainerRequest(Ore, false, 5));
        Assert.Equal((RestockFailure.Travel, "no route"), (lost.Failure, lost.Detail));
    }
}
