namespace RelicTracker.Runner.Leves;

public static class LeveUnlock
{
    // The game takes any one of these for the others.
    private static readonly uint[] Starters =
    [
        220, // Leves of Bentbranch
        687, // Leves of Horizon
        693, // Leves of Swiftperch
    ];

    public static uint? Missing(uint quest, Func<uint, bool> isDone, Func<uint, bool> isOpen)
    {
        if (!Starters.Contains(quest))
        {
            return isDone(quest) ? null : quest;
        }

        return Starters.Any(isDone) ? null : Starters.FirstOrDefault(isOpen, quest);
    }
}
