namespace RelicTracker.Runner.Collectables;

public enum FishStep { Catch, HandIn, Full }

public static class FishBatch
{
    // Each collectable takes a slot of its own, and so does every other kind of fish that bites.
    public const int SpareSlots = 10;
    public const int SmallestBatch = 10;

    public static (FishStep Step, uint Amount) Next(uint missing, uint held, int freeSlots)
    {
        var room = (uint)Math.Max(0, freeSlots - SpareSlots);
        return missing <= room ? (FishStep.Catch, missing)
            : held > 0 ? (FishStep.HandIn, 0)
            : room >= SmallestBatch ? (FishStep.Catch, room)
            : (FishStep.Full, 0);
    }
}
