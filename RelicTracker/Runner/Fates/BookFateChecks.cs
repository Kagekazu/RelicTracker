namespace RelicTracker.Runner.Fates;

public sealed class BookFateChecks
{
    public const long EveryMs = 10 * 60_000;
    public const long LookMs = 2 * 60_000;

    private long last = long.MinValue;
    private uint lastZone;

    public StepAction CheckAction(string label, Func<long> clockMs, Func<IReadOnlyList<uint>> zones, Func<uint> here, Func<bool> done,
        Func<uint, FateFarm> create, Func<FateFarm, string?> why, Func<FateFarm, string?> status)
    {
        FateFarm? farm = null;
        var zone = 0u;
        return new(
            label,
            () =>
            {
                zone = Next(zones(), here());
                Checked(clockMs(), zone);
                farm = create(zone);
                farm.Start();
                return null;
            },
            () =>
            {
                farm?.Update();
                return farm is { Finished: false };
            },
            // Once it ran, success is the farm's; the clock would fail a check that took longer than the interval.
            () => done() || (farm is null ? !Due(clockMs()) : farm is { Finished: true, Failure: FarmFailure.None }),
            () => farm?.Abort(),
            // The runner calls this for a check it skipped too; that one must not restart the clock.
            () =>
            {
                if (farm is not null)
                {
                    Checked(clockMs(), zone);
                }
            },
            () => farm is null ? null : why(farm),
            () => farm is null ? null : status(farm),
            DrivesItself: true);
    }

    public bool Due(long now) => last == long.MinValue || now - last >= EveryMs;

    public void Checked(long now, uint zone) => (last, lastZone) = (now, zone);

    public uint Next(IReadOnlyList<uint> zones, uint here)
    {
        if (zones.Count == 0)
        {
            return 0;
        }

        if (zones.Contains(here) && (here != lastZone || zones.Count == 1))
        {
            return here;
        }

        return zones.SkipWhile(zone => zone != lastZone).Skip(1).Concat(zones).First(zone => zone != lastZone || zones.Count == 1);
    }
}
