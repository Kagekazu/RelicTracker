using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class BagCleanupTests
{
    private const uint Shell = 5458;
    private const uint Hide = 5259;
    private const uint Relic = 7883;
    private const int Slots = 10;

    private sealed class FakeBags : IBagWorld
    {
        public readonly Dictionary<int, (uint Item, int Count)> Held = [];
        public bool Ready { get; set; } = true;
        public bool InCombat { get; set; }
        public bool Killed;
        public bool JustKilled() => Killed;
        public bool CanDiscard => !InCombat;
        public bool Refuses, Ignores;
        public int Tries;
        public int FreeSlots => Slots - Held.Count;
        public IReadOnlyList<BagItem> Items => [.. Held.Select(entry => new BagItem(0, entry.Key, entry.Value.Item, entry.Value.Count))];

        public bool IsJunk(uint item) => item is Shell or Hide;

        public bool Discard(BagItem item)
        {
            Tries++;
            if (!Refuses && !Ignores)
            {
                Held.Remove(item.Slot);
            }

            return !Refuses;
        }

        public void Fill(int from, int to, uint item, int count = 1)
        {
            for (var slot = from; slot < to; slot++)
            {
                Held[slot] = (item, count);
            }
        }
    }

    private readonly FakeBags bags = new();
    private readonly List<(uint Item, int Count)> reported = [];
    private readonly List<int> warnings = [];
    private bool enabled = true;
    private long now;
    private readonly BagCleanup cleanup;

    public BagCleanupTests() => cleanup = new(bags, () => now, () => enabled, gone => reported.AddRange(gone), warnings.Add);

    private void Run(int seconds = 20)
    {
        for (var tick = 0; tick < seconds * 10; tick++)
        {
            cleanup.Update(true);
            now += 100;
        }
    }

    private void Idle(bool ended = false)
    {
        for (var tick = 0; tick < 200; tick++)
        {
            cleanup.Update(false, ended);
            now += 100;
        }
    }

    private void Loot(int from, int to, uint item, int count = 1)
    {
        bags.InCombat = true;
        Run(2);
        bags.Fill(from, to, item, count);
        Run(2);
        bags.InCombat = false;
    }

    [Fact]
    public void JunkFromFightsGoesOnceTheBagsAreNearlyFull()
    {
        bags.Fill(0, 3, Relic);
        Run(1);
        Loot(3, 5, Shell, 4);
        Loot(5, 6, Hide);
        Run();
        Assert.Equal([0, 1, 2], bags.Held.Keys.Order());
        Assert.Equal([(Shell, 8), (Hide, 1)], reported);
        Assert.Empty(warnings);
    }

    [Fact]
    public void NothingGoesWhileThereIsRoom()
    {
        Run(1);
        Loot(0, 4, Shell);
        Run();
        Assert.Equal(4, bags.Held.Count);
        Assert.Equal(0, bags.Tries);
    }

    [Fact]
    public void WhatWasHeldAtTheStartIsNeverDiscarded()
    {
        bags.Fill(0, 1, Shell);
        Run(1);
        Loot(1, 8, Shell);
        Run();
        Assert.Equal(8, bags.Held.Count);
        Assert.Equal([2], warnings);
    }

    [Fact]
    public void WhatWasHeldStaysThePlayersAfterItRanOut()
    {
        bags.Fill(0, 1, Shell);
        Run(1);
        bags.Held.Clear();
        Run(1);
        Loot(0, 7, Shell);
        Run();
        Assert.Equal(7, bags.Held.Count);
    }

    [Fact]
    public void WhatCameInOutsideAFightIsNeverDiscarded()
    {
        Run(1);
        bags.Fill(0, 7, Shell);
        Run();
        Assert.Equal(7, bags.Held.Count);
    }

    [Fact]
    public void BuyingMoreOfALootedItemMakesItThePlayers()
    {
        Run(1);
        Loot(0, 1, Shell);
        Run();
        bags.Fill(1, 7, Shell);
        Run();
        Assert.Equal(7, bags.Held.Count);
    }

    [Fact]
    public void OnlyJunkGoes()
    {
        Run(1);
        Loot(0, 7, Relic);
        Run();
        Assert.Equal(7, bags.Held.Count);
    }

    [Fact]
    public void ItWaitsForTheFightToEnd()
    {
        Run(1);
        bags.InCombat = true;
        Run(1);
        bags.Fill(0, Slots, Shell);
        Run();
        Assert.Equal(0, bags.Tries);
        Assert.False(cleanup.Full);
        bags.InCombat = false;
        Run();
        Assert.Empty(bags.Held);
    }

    [Fact]
    public void LootFromTheStepBeforeStillCounts()
    {
        Run(1);
        Loot(0, 2, Shell);
        Run(60);
        Loot(2, 5, Hide);
        Run();
        Assert.Empty(bags.Held);
    }

    [Fact]
    public void LootLeftByTheRunBeforeStillCounts()
    {
        Run(1);
        Loot(0, 4, Shell);
        Run();
        Idle();
        Assert.Equal(4, bags.Held.Count);
        Loot(4, 5, Hide);
        Run();
        Assert.Empty(bags.Held);
    }

    [Fact]
    public void MoreOfItGotBetweenRunsMakesItThePlayers()
    {
        Run(1);
        Loot(0, 4, Shell);
        Run();
        Idle();
        bags.Held.Clear();
        Idle();
        bags.Fill(0, 2, Shell);
        Idle();
        Loot(2, 7, Shell);
        Run();
        Assert.Equal(7, bags.Held.Count);
    }

    [Fact]
    public void AnotherCharacterStartsOver()
    {
        Run(1);
        Loot(0, 4, Shell);
        Run();
        cleanup.Forget();
        Loot(4, 6, Shell);
        Run();
        Assert.Equal(6, bags.Held.Count);
    }

    [Fact]
    public void AKillWithoutCombatStillCountsAsAFight()
    {
        Run(1);
        bags.Killed = true;
        bags.Fill(0, 5, Shell);
        Run(1);
        bags.Killed = false;
        Run();
        Assert.Empty(bags.Held);
    }

    [Fact]
    public void AFinishedBookClearsJunkWithRoomLeftButNotWhatWasBought()
    {
        bags.Fill(0, 1, Relic);
        Run(1);
        Loot(1, 3, Shell);
        Run();
        bags.Fill(3, 4, Hide);
        Run();
        cleanup.Tidy();
        Run();
        Assert.Equal([0, 3], bags.Held.Keys.Order());
        Assert.Equal([(Shell, 2)], reported);

        Loot(4, 5, Shell);
        Run();
        Assert.Equal(3, bags.Held.Count);
    }

    [Fact]
    public void AFinishedRunStillClearsItsJunkButAStoppedOneDoesnt()
    {
        Run(1);
        Loot(0, 2, Shell);
        Run();
        cleanup.Tidy();
        Idle();
        Assert.Equal(2, bags.Held.Count);

        Run(1);
        cleanup.Tidy();
        Idle(ended: true);
        Assert.Empty(bags.Held);
        Assert.Equal([(Shell, 2)], reported);
    }

    [Fact]
    public void TurnedOffItOnlyWarnsOnce()
    {
        enabled = false;
        Run(1);
        Loot(0, 7, Shell);
        Run();
        Assert.Equal(7, bags.Held.Count);
        Assert.Equal([3], warnings);
        bags.Held.Clear();
        Run(2);
        Loot(0, 6, Shell);
        Run();
        Assert.Equal([3, 4], warnings);
    }

    [Fact]
    public void FullMeansNoRoomAndNothingToDiscard()
    {
        bags.Fill(0, Slots, Relic);
        Assert.False(cleanup.Full);
        Run(1);
        Assert.True(cleanup.Full);
        bags.Held.Remove(0);
        Run(2);
        Assert.False(cleanup.Full);
    }

    [Fact]
    public void ARefusedDiscardIsTriedAgainLater()
    {
        Run(1);
        bags.Refuses = true;
        Loot(0, 5, Shell);
        Run(25);
        Assert.InRange(bags.Tries, 2, 4);
        bags.Refuses = false;
        Run();
        Assert.Empty(bags.Held);
    }

    [Fact]
    public void AnItemTheGameKeepsRefusingIsGivenUp()
    {
        Run(1);
        bags.Refuses = true;
        Loot(0, Slots, Shell);
        Run(120);
        Assert.Equal(6, bags.Tries);
        Assert.Equal([0], warnings);
        Assert.True(cleanup.Full);
    }

    [Fact]
    public void AnItemThatStaysIsLeftAloneAfterAWhile()
    {
        Run(1);
        bags.Ignores = true;
        Loot(0, 6, Shell);
        Run(60);
        Assert.Equal(1, bags.Tries);
        Assert.Empty(reported);
        Assert.Equal([4], warnings);
    }

    [Fact]
    public void BagsThatArentLoadedSayNothing()
    {
        bags.Fill(0, 3, Shell);
        Run(1);
        bags.Ready = false;
        bags.Held.Clear();
        Run();
        bags.Ready = true;
        Loot(0, 8, Shell);
        Run();
        Assert.Equal(8, bags.Held.Count);
    }
}
