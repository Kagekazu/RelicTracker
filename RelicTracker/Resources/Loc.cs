namespace RelicTracker.Resources;

public static class Loc
{
    public static string Format(string format, params object?[] args) =>
        string.Format(Localization.Current, format, args);
}
