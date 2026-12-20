namespace RelicTracker.Runner;

public static class LightDuties
{
    // Job levels from consolegameswiki's recommended duties for Nexus light and Mahatma.
    private static readonly (int JobLevel, uint[] Duties)[] ByJobLevel =
    [
        (100, [110]), // The Final Coil of Bahamut - Turn 4
        (80, [63, 67, 5]), // The Bowl of Embers (Extreme), Thornmarch (Extreme), the Aurum Vale
        (0, [1]), // The Thousand Maws of Toto-Rak
    ];

    private const int TamTaraLevel = 70;
    private const uint TamTara = 2;

    public static uint Pick(int jobLevel, bool mahatma, IReadOnlySet<uint> failed, Func<uint, bool> available)
    {
        uint[] order = [.. ByJobLevel.Where(entry => jobLevel >= entry.JobLevel)
            .SelectMany(entry => entry.JobLevel == 0 && mahatma && jobLevel >= TamTaraLevel ? entry.Duties.Prepend(TamTara) : entry.Duties)
            .Where(duty => !failed.Contains(duty))];
        return order.FirstOrDefault(available, order.LastOrDefault());
    }
}
