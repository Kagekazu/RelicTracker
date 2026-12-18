namespace RelicTracker.Runner;

public interface IGearWorld
{
    float LowestCondition { get; }
    bool InCombat { get; }
    bool Busy { get; }
    bool InConversation { get; }
    void RepairStep(bool atNpc);
    bool WindowOpen { get; }
    void CloseWindow();
    bool StartTrip();
    bool Travelling { get; }
    void StopTrip();
}

// Repairs worn gear once it falls to the chosen percent: by the player's own hand first, then at a repair NPC.
// A repair that can't be done only costs its time once in a while; the run goes on without it.
public sealed class GearRepair(IGearWorld world, Func<long> clockMs, Func<int> percent)
{
    private const float Repaired = 99f;
    private const long StepMs = 500;
    private const long SelfMs = 20_000;
    private const long NpcMs = 3 * 60_000;
    private const long AgainMs = 30 * 60_000;

    private long? started;
    private long lastStep;
    private long againAt = long.MinValue;
    private bool atNpc;

    public bool Needed => started is not null
                          || (percent() > 0 && clockMs() >= againAt && !world.InCombat && world.LowestCondition <= percent());

    // True while a repair is needed or under way.
    public bool Update()
    {
        if (!Needed)
        {
            return false;
        }

        var now = clockMs();
        if (started is null)
        {
            (started, lastStep, atNpc) = (now, now - StepMs, false);
        }

        var elapsed = now - started.Value;
        var repaired = world.LowestCondition >= Repaired;
        if (repaired && !world.Busy && !world.InConversation && !world.WindowOpen)
        {
            started = null;
            return false;
        }

        if (elapsed <= (atNpc ? NpcMs : SelfMs))
        {
            if (!world.Busy && !(atNpc && world.Travelling) && now - lastStep >= StepMs)
            {
                lastStep = now;
                if (repaired)
                {
                    world.CloseWindow();
                }
                else
                {
                    world.RepairStep(atNpc);
                }
            }

            return true;
        }

        world.CloseWindow();
        if (!atNpc && !repaired && world.StartTrip())
        {
            (started, atNpc) = (now, true);
            return true;
        }

        Leave();
        againAt = repaired ? againAt : now + AgainMs;
        return false;
    }

    public void Cancel()
    {
        if (started is not null)
        {
            world.CloseWindow();
            Leave();
        }
    }

    private void Leave()
    {
        if (atNpc)
        {
            world.StopTrip();
        }

        started = null;
    }
}
