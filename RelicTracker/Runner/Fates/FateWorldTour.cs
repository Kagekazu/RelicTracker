namespace RelicTracker.Runner.Fates;

public interface IWorldTravel
{
    uint World { get; }
    uint Territory { get; }
    string? Visit(uint world);
    bool Travelling { get; }
    bool TravelStopped { get; }
    string? TravelError { get; }
    void StopTravel();
}

public sealed class FateWorldTour(IWorldTravel travel, Func<long> clockMs, IReadOnlyList<uint> others, Func<IReadOnlyList<uint>> zones, Func<bool> done,
    Func<uint, bool, FateFarm> look, Func<FateFarm> stay, Action<string>? log = null) : IRun
{
    private const long SettleMs = 5_000;
    private const int MaxRefusals = 3;

    private readonly Queue<uint> worlds = new(others);
    private readonly HashSet<uint> seen = [];
    private uint home;
    private uint from;
    private bool leftHome;
    private int refusals;
    private long settledAt;

    public bool Finished { get; private set; }

    public string? Error { get; private set; }

    public uint Visiting { get; private set; }

    public bool WorldComesNext => worlds.Count > 0 && zones().All(seen.Contains);

    public FateFarm? Farm { get; private set; }

    public FateFarm? FailedFarm { get; private set; }

    public void Start() => home = travel.World;

    public void Update()
    {
        if (Finished)
        {
            return;
        }

        if (Visiting != 0)
        {
            if (!travel.Travelling && travel.World != 0)
            {
                Arrive();
            }

            return;
        }

        // The book can read as empty for a moment after a transfer, which looks like a finished one.
        if (clockMs() < settledAt)
        {
            return;
        }

        if (Farm is { } farm)
        {
            farm.Update();
            if (!farm.Finished)
            {
                return;
            }

            Farm = null;
            if (farm.Failure != FarmFailure.None)
            {
                FailedFarm = farm;
                Finished = true;
                return;
            }
        }

        if (done())
        {
            if (travel.World == home || refusals >= MaxRefusals)
            {
                Finished = true;
                return;
            }

            Visit(home);
        }
        else if (zones().Where(zone => !seen.Contains(zone)).OrderByDescending(zone => zone == travel.Territory).FirstOrDefault() is var next and not 0)
        {
            seen.Add(next);
            Run(look(next, travel.World == home));
        }
        else if (worlds.TryDequeue(out var world))
        {
            Visit(world);
        }
        else
        {
            refusals = 0;
            Run(stay());
        }
    }

    public void Abort()
    {
        Farm?.Abort();
        Farm = null;
        if (Visiting != 0)
        {
            travel.StopTravel();
        }

        Finished = true;
    }

    private void Run(FateFarm farm)
    {
        Farm = farm;
        farm.Start();
    }

    private void Visit(uint world)
    {
        from = travel.World;
        log?.Invoke($"FATE worlds: {from} -> {world}");
        if (travel.Visit(world) is { } error)
        {
            Refuse(world, error);
            return;
        }

        Visiting = world;
    }

    private void Arrive()
    {
        var world = Visiting;
        Visiting = 0;
        if (travel.World == world)
        {
            leftHome = true;
            refusals = 0;
            settledAt = clockMs() + SettleMs;
            worlds.Enqueue(from);
            seen.Clear();
        }
        else if (travel.TravelStopped)
        {
            Error = travel.TravelError;
            Finished = true;
        }
        else
        {
            Refuse(world, travel.TravelError);
        }
    }

    private void Refuse(uint world, string? error)
    {
        log?.Invoke($"FATE worlds: {world} refused: {error}");
        settledAt = clockMs() + SettleMs;
        if (++refusals >= MaxRefusals && !leftHome)
        {
            worlds.Clear();
        }
    }
}
