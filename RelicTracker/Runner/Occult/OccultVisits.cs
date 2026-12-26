namespace RelicTracker.Runner.Occult;

public sealed class OccultVisits(Func<int> worth)
{
    private int? before;

    public void Begin() => before ??= worth();

    public bool EndedWithGain()
    {
        var gained = worth() > before;
        before = null;
        return gained;
    }
}
