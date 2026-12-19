using RelicTracker.Runner.Maps;
using Xunit;

namespace RelicTracker.Tests;

public class MapHuntTests
{
    private long now;

    private sealed class FakeWorld : IMapWorld
    {
        public int Deciphers, Digs, Opens, Yeses, Fights, FightStops, FightFrames;
        public bool GuardiansBeaten, GuardiansNeverDie;
        public string Question = "Open the coffer?";
        public bool SlowToActivate;

        public uint Reward { get; set; }
        public bool MapHeld { get; set; } = true;
        public bool MapActive { get; set; }
        public bool Dead { get; set; }
        public bool Busy => false;
        public bool InHunt { get; set; }
        public int LeaveChecks;
        public bool Mounted { get; set; }
        public bool Threatened { get; set; }
        public bool Travelling { get; set; }
        public string? TravelError { get; private set; }
        public bool CofferUnreachable;
        public bool CofferThere { get; set; }
        public bool CofferInReach { get; set; }
        public string? QuestionText { get; set; }

        public bool DigRefused;

        public void Dismount() => Mounted = false;

        public void Decipher()
        {
            Deciphers++;
            (MapHeld, MapActive) = (false, !SlowToActivate);
        }

        public bool Dig()
        {
            Digs++;
            CofferThere = !DigRefused;
            return !DigRefused;
        }

        public string? TravelToSpot()
        {
            Mounted = true;
            return null;
        }

        public string? TravelToCoffer()
        {
            (CofferInReach, TravelError) = (!CofferUnreachable, CofferUnreachable ? "no route" : null);
            return null;
        }

        public void StopTravel() => Travelling = false;

        public void OpenCoffer()
        {
            Opens++;
            if (GuardiansBeaten)
            {
                (Reward, CofferThere) = (Reward + 5, false);
            }
            else
            {
                QuestionText = Question;
            }
        }

        public bool IsCofferQuestion(string question) => question == "Open the coffer?";

        public void AnswerYes()
        {
            Yeses++;
            (QuestionText, Threatened, MapActive, InHunt) = (null, true, false, true);
        }

        public string? StartFighting()
        {
            Fights++;
            return null;
        }

        public void KeepFighting() { }

        public void TargetGuardian()
        {
            if (++FightFrames > 20 && !GuardiansNeverDie)
            {
                (Threatened, GuardiansBeaten) = (false, true);
            }
        }

        public void StopFighting() => FightStops++;
    }

    private MapHunt Run(FakeWorld world, long ms)
    {
        var hunt = new MapHunt(world, () => now);
        hunt.Start();
        for (var end = now + ms; now < end && !hunt.Finished; now += 250)
        {
            hunt.Update();
            if (world.Reward > 0 && ++world.LeaveChecks == 20)
            {
                world.InHunt = false;
            }
        }

        return hunt;
    }

    [Fact]
    public void DeciphersDigsFightsAndOpensTwice()
    {
        var world = new FakeWorld();
        var hunt = Run(world, 120_000);
        Assert.True(hunt.Finished);
        Assert.Equal(MapFailure.None, hunt.Failure);
        Assert.Equal((5u, 1, 1, 2, 1), (world.Reward, world.Deciphers, world.Digs, world.Opens, world.Yeses));
        Assert.Equal((1, 1), (world.Fights, world.FightStops));
        Assert.False(world.InHunt);
    }

    [Fact]
    public void EachStepFollowsTheOneBeforeWithoutItsRetryWait()
    {
        var world = new FakeWorld { MapHeld = false, MapActive = true };
        Run(world, 3_000);
        Assert.Equal((1, 1, 1, 1), (world.Digs, world.Opens, world.Yeses, world.Fights));

        world = new() { MapHeld = false, MapActive = true, DigRefused = true };
        Run(world, 3_000);
        Assert.InRange(world.Digs, 4, 6);
    }

    [Fact]
    public void ACofferThatCantBeReachedStopsWithTheReason()
    {
        var world = new FakeWorld { MapHeld = false, MapActive = true, CofferThere = true, CofferUnreachable = true };
        var hunt = Run(world, 10_000);
        Assert.Equal((MapFailure.Travel, "no route", 0), (hunt.Failure, hunt.Detail, world.Opens));
    }

    [Fact]
    public void FinishesACofferLeftBehindByAStoppedHunt()
    {
        var world = new FakeWorld { MapHeld = true, InHunt = true, CofferThere = true, Threatened = true };
        var hunt = Run(world, 120_000);
        Assert.Equal(MapFailure.None, hunt.Failure);
        Assert.Equal((5u, 0, 0, 1), (world.Reward, world.Deciphers, world.Digs, world.Opens));
    }

    [Fact]
    public void PicksUpADecipheredMapWithItsCofferAlreadyDug()
    {
        var world = new FakeWorld { MapHeld = false, MapActive = true, CofferThere = true, GuardiansBeaten = true };
        var hunt = Run(world, 60_000);
        Assert.Equal(MapFailure.None, hunt.Failure);
        Assert.Equal((5u, 0, 0, 1), (world.Reward, world.Deciphers, world.Digs, world.Opens));
    }

    [Fact]
    public void AMapThatTakesAMomentToActivateIsNotAFailure()
    {
        var world = new FakeWorld { SlowToActivate = true };
        var hunt = new MapHunt(world, () => now);
        hunt.Start();
        for (var i = 0; i < 20; i++)
        {
            now += 100;
            hunt.Update();
        }

        Assert.False(hunt.Finished);
        world.MapActive = true;
        now += 100;
        hunt.Update();
        Assert.False(hunt.Finished);

        Assert.Equal(MapFailure.Decipher, Run(new FakeWorld { MapHeld = false }, 10_000).Failure);
    }

    [Fact]
    public void AnUnknownQuestionIsNeverAnswered()
    {
        var world = new FakeWorld { Question = "Abandon the hunt?" };
        var hunt = Run(world, 120_000);
        Assert.Equal(MapFailure.Question, hunt.Failure);
        Assert.Equal("Abandon the hunt?", hunt.Detail);
        Assert.Equal(0, world.Yeses);
    }

    [Fact]
    public void AFightThatNeverEndsStopsAndReleasesBossMod()
    {
        var world = new FakeWorld { GuardiansNeverDie = true };
        var hunt = Run(world, MapHunt.FightTimeoutMs * 2);
        Assert.Equal(MapFailure.FightTooLong, hunt.Failure);
        Assert.Equal((1, 1), (world.Fights, world.FightStops));
    }

    [Fact]
    public void DyingStops()
    {
        Assert.Equal(MapFailure.Died, Run(new FakeWorld { Dead = true }, 5_000).Failure);
    }
}
