namespace RelicTracker.Runner.Melding;

public interface IMeldWorld
{
    bool Busy { get; }
    bool Mounted { get; }
    void Dismount();
    bool WindowOpen { get; }
    bool Settled { get; }
    void Open();
    void Close();
    bool OnRightTab { get; }
    void PickTab();
    bool WeaponPicked { get; }
    bool PickWeapon();
    bool MateriaPicked { get; }
    bool PickMateria();
    bool DialogOpen { get; }
    int SuccessRate { get; }
    bool Melding { get; }
    void Confirm();
    int Melded { get; }
}

public enum MeldFailure { None, Busy, NoWindow, NotOffered, WrongItem, NotCertain, NotMelded }

public sealed class MeldRun(IMeldWorld world, Func<long> clockMs, int wanted) : PhasedRun<MeldRun.Phase, MeldFailure>(clockMs, RetryMs, Phase.Done)
{
    private const long RetryMs = 1_500;
    private const long BusyTimeoutMs = 60_000;
    private const long StepTimeoutMs = 20_000;
    private const int Certain = 100;

    public enum Phase { Open, Pick, Confirm, Close, Done }

    private int meldedBefore;

    public override void Update()
    {
        var elapsed = Now - PhaseStarted;
        switch (CurrentPhase)
        {
            case Phase.Open:
                if (world.WindowOpen)
                {
                    Next(Phase.Pick);
                }
                else if (elapsed > BusyTimeoutMs)
                {
                    Fail(world.Busy ? MeldFailure.Busy : MeldFailure.NoWindow);
                }
                else if (world.Mounted)
                {
                    if (Due())
                    {
                        world.Dismount();
                    }
                }
                else if (!world.Busy && Due())
                {
                    world.Open();
                }

                break;
            case Phase.Pick:
                if (world.Melded >= wanted)
                {
                    Next(Phase.Close);
                }
                else if (elapsed > StepTimeoutMs)
                {
                    Fail(world.WindowOpen ? MeldFailure.NotOffered : MeldFailure.NoWindow);
                }
                else if (world.DialogOpen)
                {
                    meldedBefore = world.Melded;
                    Next(Phase.Confirm);
                }
                else if (world.Settled && Due())
                {
                    Pick();
                }

                break;
            case Phase.Confirm:
                if (world.Melded > meldedBefore)
                {
                    Next(Phase.Pick);
                }
                else if (elapsed > StepTimeoutMs)
                {
                    Fail(MeldFailure.NotMelded);
                }
                else if (world is { DialogOpen: true, Melding: true } && Due())
                {
                    if (!world.WeaponPicked || !world.MateriaPicked)
                    {
                        Fail(MeldFailure.WrongItem);
                    }
                    else if (world.SuccessRate < Certain)
                    {
                        Fail(MeldFailure.NotCertain);
                    }
                    else
                    {
                        world.Confirm();
                    }
                }

                break;
            case Phase.Close:
                // The window is gone seconds before the character is free, and teleports are refused until then.
                if (!(world.WindowOpen || world.Melding) || elapsed > StepTimeoutMs)
                {
                    Next(Phase.Done);
                }
                else if (Due())
                {
                    world.Close();
                }

                break;
        }
    }

    public override void Abort()
    {
        world.Close();
        CurrentPhase = Phase.Done;
    }

    private void Pick()
    {
        if (!world.OnRightTab)
        {
            world.PickTab();
        }
        else if (!world.WeaponPicked)
        {
            world.PickWeapon();
        }
        else
        {
            world.PickMateria();
        }
    }

    private void Fail(MeldFailure failure)
    {
        Failure = failure;
        world.Close();
        CurrentPhase = Phase.Done;
    }
}
