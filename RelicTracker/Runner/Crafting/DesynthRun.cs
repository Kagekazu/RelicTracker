namespace RelicTracker.Runner.Crafting;

public readonly record struct DesynthPart(uint Aged, uint Part, int Wanted);

public interface IDesynthWorld
{
    bool Busy { get; }
    bool Mounted { get; }
    void Dismount();
    int Held(uint item);
    void Open(uint item);
    bool DialogOpen { get; }
    void Confirm();
    bool ResultOpen { get; }
    void CloseResult();
}

public enum DesynthFailure { None, Busy, NoDialog, NotDone }

public sealed class DesynthRun(IDesynthWorld world, Func<long> clockMs, IReadOnlyList<DesynthPart> parts) : PhasedRun<DesynthRun.Phase, DesynthFailure>(clockMs, RetryMs, Phase.Done)
{
    private const long RetryMs = 2_000;
    private const long BusyTimeoutMs = 60_000;
    private const long StepTimeoutMs = 15_000;

    public enum Phase { Pick, Dialog, Result, Done }

    private uint current;
    private int heldBefore;

    public int Tries { get; private set; }

    public override void Update()
    {
        var elapsed = Now - PhaseStarted;
        switch (CurrentPhase)
        {
            case Phase.Pick:
                if (parts.FirstOrDefault(part => world.Held(part.Aged) > 0 && world.Held(part.Part) < part.Wanted) is not { Aged: not 0 } next)
                {
                    if (!world.ResultOpen)
                    {
                        Next(Phase.Done);
                    }
                    else if (Due())
                    {
                        world.CloseResult();
                    }
                }
                else if (elapsed > BusyTimeoutMs)
                {
                    Fail(DesynthFailure.Busy);
                }
                else if (world.ResultOpen)
                {
                    if (Due())
                    {
                        world.CloseResult();
                    }
                }
                else if (world.Mounted)
                {
                    if (Due())
                    {
                        world.Dismount();
                    }
                }
                else if (!world.Busy)
                {
                    current = next.Aged;
                    heldBefore = world.Held(current);
                    world.Open(current);
                    Next(Phase.Dialog);
                }

                break;
            case Phase.Dialog:
                if (world.DialogOpen)
                {
                    world.Confirm();
                    Next(Phase.Result);
                }
                else if (elapsed > StepTimeoutMs)
                {
                    Fail(DesynthFailure.NoDialog);
                }

                break;
            case Phase.Result:
                if (world.Held(current) < heldBefore)
                {
                    Tries++;
                    Next(Phase.Pick);
                }
                else if (elapsed > StepTimeoutMs)
                {
                    Fail(DesynthFailure.NotDone);
                }
                else if (world.DialogOpen && elapsed > RetryMs && Due())
                {
                    world.Confirm();
                }

                break;
        }
    }

    public override void Abort() => CurrentPhase = Phase.Done;

    private void Fail(DesynthFailure failure)
    {
        Failure = failure;
        CurrentPhase = Phase.Done;
    }
}
