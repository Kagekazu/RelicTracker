namespace RelicTracker.Runner.Leves;

public interface ILeveSteps
{
    bool Held(uint leve);
    bool CanDo(uint leve);
    bool CanAccept { get; }
    IRun Accept(uint leve, bool takeFiller);
    IReadOnlyList<uint> Offered(uint leve);
    IRun Run(uint leve);
    IRun Collect(uint leve);
    string? Why(IRun run);
}

public enum LeveQuestFailure { None, NotOffered, NoAllowance, Step }

// Gets one leve into the journal and, when Reliquary can do its kind, done and handed in. A levemete only offers
// some of its leves at a time; doing and handing in another one of them changes the offer.
public sealed class LeveQuest(ILeveSteps steps, uint target, int rotations) : IRun
{
    private IRun? current;
    private Action? then;
    private int rotated;

    public bool Finished { get; private set; }

    public LeveQuestFailure Failure { get; private set; }

    public string? Detail { get; private set; }

    public uint Filler { get; private set; }

    public void Start() => Begin(target);

    public void Update()
    {
        if (Finished || current is null)
        {
            return;
        }

        current.Update();
        if (current.Finished)
        {
            var next = then;
            (current, then) = (null, null);
            next?.Invoke();
        }
    }

    public void Abort()
    {
        current?.Abort();
        Finished = true;
    }

    private void Begin(uint leve)
    {
        if (leve == 0 || (leve == target && steps.Held(leve) && !steps.CanDo(leve)))
        {
            Finished = true;
        }
        else if (steps.Held(leve))
        {
            Go(steps.Run(leve), () => Go(steps.Collect(leve), () => Begin(leve == target ? 0 : target)));
        }
        else if (!steps.CanAccept)
        {
            Fail(LeveQuestFailure.NoAllowance, null);
        }
        else
        {
            Go(steps.Accept(leve, leve == target && rotated < rotations), () => Accepted(leve));
        }
    }

    private void Accepted(uint leve)
    {
        if (steps.Held(leve))
        {
            Begin(leve);
            return;
        }

        var filler = leve == target && ++rotated <= rotations
            ? steps.Offered(leve).Where(other => other != target && steps.CanDo(other)).OrderByDescending(steps.Held).FirstOrDefault()
            : 0;
        if (filler == 0)
        {
            Fail(LeveQuestFailure.NotOffered, null);
            return;
        }

        Filler = filler;
        Begin(filler);
    }

    private void Go(IRun run, Action next)
    {
        current = run;
        then = () =>
        {
            if (steps.Why(run) is { } why)
            {
                Fail(LeveQuestFailure.Step, why);
            }
            else
            {
                next();
            }
        };
        run.Start();
    }

    private void Fail(LeveQuestFailure failure, string? detail)
    {
        Failure = failure;
        Detail = detail;
        Finished = true;
    }
}
