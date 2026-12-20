using RelicTracker.Runner.Melding;
using Xunit;

namespace RelicTracker.Tests;

public class MeldRunTests
{
    private readonly FakeWorld world = new();
    private long now;

    private sealed class FakeWorld : IMeldWorld
    {
        public int Chance = 100;
        public bool PicksWrongWeapon;
        public int Confirms;

        public bool Busy => false;
        public bool Mounted { get; private set; } = true;
        public void Dismount() => Mounted = false;
        public bool WindowOpen { get; private set; }
        public bool Settled => WindowOpen;
        public void Open() => WindowOpen = true;

        public void Close() => (WindowOpen, DialogOpen) = (false, false);

        public bool OnRightTab { get; private set; }
        public void PickTab() => OnRightTab = true;
        public bool WeaponPicked { get; private set; }

        public bool PickWeapon() => WeaponPicked = true;

        public bool MateriaPicked { get; private set; }

        public bool PickMateria()
        {
            WeaponPicked = !PicksWrongWeapon;
            return MateriaPicked = DialogOpen = true;
        }

        public bool DialogOpen { get; private set; }
        public int SuccessRate => Chance;
        public bool NeverReady;
        public int DialogChecks;
        public int StillMelding;
        public bool Melding => DialogOpen ? !NeverReady && ++DialogChecks > 3 : StillMelding > 0 && StillMelding-- > 0;

        public void Confirm()
        {
            Assert.True(DialogChecks > 3);
            (DialogChecks, StillMelding) = (0, 8);
            Confirms++;
            Melded++;
            (DialogOpen, MateriaPicked) = (false, false);
        }

        public int Melded { get; set; }
    }

    private MeldFailure Run()
    {
        MeldRun run = new(world, () => now, 2);
        run.Start();
        for (var frame = 0; frame < 500 && !run.Finished; frame++)
        {
            now += 500;
            run.Update();
        }

        Assert.True(run.Finished);
        Assert.False(world.WindowOpen);
        return run.Failure;
    }

    [Fact]
    public void MeldsUntilBothAreIn()
    {
        Assert.Equal(MeldFailure.None, Run());
        Assert.Equal((2, 2), (world.Melded, world.Confirms));
    }

    [Fact]
    public void WaitsUntilTheCharacterHasStoppedMelding()
    {
        Assert.Equal(MeldFailure.None, Run());
        Assert.Equal(0, world.StillMelding);
    }

    [Fact]
    public void OnlyTheMissingOneIsMelded()
    {
        world.Melded = 1;
        Assert.Equal(MeldFailure.None, Run());
        Assert.Equal(1, world.Confirms);
    }

    [Fact]
    public void NothingIsConfirmedBeforeTheGameIsReady()
    {
        world.NeverReady = true;
        Assert.Equal((MeldFailure.NotMelded, 0), (Run(), world.Confirms));
    }

    [Fact]
    public void AnUncertainMeldIsNeverConfirmed()
    {
        world.Chance = 99;
        Assert.Equal((MeldFailure.NotCertain, 0), (Run(), world.Confirms));
    }

    [Fact]
    public void AnotherWeaponIsNeverMelded()
    {
        world.PicksWrongWeapon = true;
        Assert.Equal((MeldFailure.WrongItem, 0), (Run(), world.Confirms));
    }
}
