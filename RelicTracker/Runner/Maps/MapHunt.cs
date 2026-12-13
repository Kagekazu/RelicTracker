namespace RelicTracker.Runner.Maps;

public interface IMapWorld
{
    uint Reward { get; }
    bool MapHeld { get; }
    bool MapActive { get; }
    // The hunt counts as a duty from opening the coffer until its reward is out.
    bool InHunt { get; }
    bool Dead { get; }
    bool Busy { get; }
    bool Mounted { get; }
    bool Threatened { get; }
    void Dismount();
    void Decipher();
    void Dig();
    string? TravelToSpot();
    string? TravelToCoffer();
    bool Travelling { get; }
    string? TravelError { get; }
    void StopTravel();
    bool CofferThere { get; }
    bool CofferInReach { get; }
    void OpenCoffer();
    string? QuestionText { get; }
    bool IsCofferQuestion(string question);
    void AnswerYes();
    string? StartFighting();
    void KeepFighting();
    void TargetGuardian();
    void StopFighting();
}

public enum MapFailure { None, Died, Decipher, Travel, Dig, Fighting, FightTooLong, Question, Coffer }

// The first opening uses the map up and calls guardians; the second one pays.
public sealed class MapHunt(IMapWorld world, Func<long> clockMs) : IRun
{
    public const long FightTimeoutMs = 10 * 60_000;
    private const long TravelTimeoutMs = 10 * 60_000;
    private const long StepTimeoutMs = 60_000;
    private const long RetryMs = 4_000;
    private const long CalmMs = 2_000;
    private const long LeaveMs = 30_000;
    private const long FightCheckMs = 1_000;
    private const long MapGoneMs = 5_000;

    private enum Phase { Decipher, Travel, Dig, Coffer, Leave, Done }

    private Phase phase;
    private long phaseStarted;
    private long lastAction = long.MinValue;
    private long? fightStarted;
    private long? calmSince;
    private long? mapGoneSince;
    private long lastFightCheck;
    private uint rewardBefore;
    private bool travelStarted;

    public bool Finished => phase == Phase.Done;

    public MapFailure Failure { get; private set; }

    public string? Detail { get; private set; }

    public void Start()
    {
        rewardBefore = world.Reward;
        Next(!world.MapActive && world.CofferThere ? Phase.Coffer : Phase.Decipher);
    }

    public void Update()
    {
        if (Finished)
        {
            return;
        }

        if (world.Reward > rewardBefore && phase != Phase.Leave)
        {
            Next(Phase.Leave);
        }

        if (world.Dead)
        {
            Fail(MapFailure.Died, null);
            return;
        }

        if (phase != Phase.Travel && Fight())
        {
            return;
        }

        var now = clockMs();
        switch (phase)
        {
            case Phase.Decipher:
                if (world.MapActive)
                {
                    Next(Phase.Travel);
                }
                else if (now - phaseStarted > StepTimeoutMs || now - mapGoneSince > MapGoneMs)
                {
                    Fail(MapFailure.Decipher, null);
                }
                else if (!world.MapHeld)
                {
                    // The map leaves the bags a moment before the hunt counts as active.
                    mapGoneSince ??= now;
                }
                else if (!world.InHunt && OnFoot() && Due(now))
                {
                    world.Decipher();
                }

                break;
            case Phase.Travel:
                Travel(now);
                break;
            case Phase.Dig:
                if (world.CofferThere)
                {
                    Next(Phase.Coffer);
                }
                else if (now - phaseStarted > StepTimeoutMs)
                {
                    Fail(MapFailure.Dig, null);
                }
                else if (OnFoot() && Due(now))
                {
                    world.Dig();
                }

                break;
            case Phase.Coffer:
                Coffer(now);
                break;
            case Phase.Leave:
                // Travelling on or entering a duty is refused while the hunt still counts as one.
                if ((!world.InHunt && !world.Busy) || now - phaseStarted > LeaveMs)
                {
                    Stop();
                }

                break;
        }
    }

    public void Abort() => Stop();

    private void Coffer(long now)
    {
        if (world.QuestionText is { } question)
        {
            if (!world.IsCofferQuestion(question))
            {
                Fail(MapFailure.Question, question);
            }
            else if (Due(now))
            {
                world.AnswerYes();
            }

            return;
        }

        if (now - phaseStarted > StepTimeoutMs)
        {
            Fail(MapFailure.Coffer, null);
            return;
        }

        if (!world.CofferThere || world.Travelling)
        {
            return;
        }

        if (!world.CofferInReach)
        {
            if (Due(now) && world.TravelToCoffer() is { } error)
            {
                Fail(MapFailure.Travel, error);
            }
        }
        else if (OnFoot() && Due(now))
        {
            world.OpenCoffer();
        }
    }

    private bool Fight()
    {
        var now = clockMs();
        if (world.Threatened)
        {
            calmSince = null;
            if (fightStarted is null)
            {
                if (world.Travelling)
                {
                    world.StopTravel();
                }

                if (world.StartFighting() is { } error)
                {
                    Fail(MapFailure.Fighting, error);
                    return true;
                }

                fightStarted = now;
            }

            if (now - fightStarted > FightTimeoutMs)
            {
                Fail(MapFailure.FightTooLong, null);
                return true;
            }

            if (now - lastFightCheck >= FightCheckMs)
            {
                lastFightCheck = now;
                world.KeepFighting();
            }

            world.TargetGuardian();
            return true;
        }

        if (fightStarted is null)
        {
            return false;
        }

        calmSince ??= now;
        if (now - calmSince < CalmMs)
        {
            return true;
        }

        fightStarted = null;
        world.StopFighting();
        Next(phase);
        return true;
    }

    private void Travel(long now)
    {
        if (!travelStarted)
        {
            if (world.Busy && now - phaseStarted < StepTimeoutMs)
            {
                return;
            }

            travelStarted = true;
            if (world.TravelToSpot() is { } error)
            {
                Fail(MapFailure.Travel, error);
            }
        }
        else if (!world.Travelling)
        {
            if (world.TravelError is { } error)
            {
                Fail(MapFailure.Travel, error);
            }
            else
            {
                Next(Phase.Dig);
            }
        }
        else if (now - phaseStarted > TravelTimeoutMs)
        {
            Fail(MapFailure.Travel, null);
        }
    }

    private bool OnFoot()
    {
        if (world.Busy)
        {
            return false;
        }

        if (!world.Mounted)
        {
            return true;
        }

        if (Due(clockMs()))
        {
            world.Dismount();
        }

        return false;
    }

    private bool Due(long now)
    {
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

    private void Stop()
    {
        if (fightStarted is not null)
        {
            fightStarted = null;
            world.StopFighting();
        }

        if (world.Travelling)
        {
            world.StopTravel();
        }

        phase = Phase.Done;
    }

    private void Fail(MapFailure failure, string? detail)
    {
        Stop();
        Failure = failure;
        Detail = detail;
    }
}
