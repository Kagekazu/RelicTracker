namespace RelicTracker.Runner;

public enum ChainMove { Stage, Prepare, Finished, Blocked, Failed }

// "Finish this relic": decides what to run after each stage run ends.
public static class RelicChain
{
    // A stage that didn't advance is blocked on the player: prepare the later stages once, then stop.
    public static ChainMove Next(int nextTier, int tierCount, int? lastTier, bool lastFailed, bool prepared) =>
        lastFailed ? ChainMove.Failed
        : nextTier >= tierCount ? ChainMove.Finished
        : lastTier != nextTier ? ChainMove.Stage
        : prepared ? ChainMove.Blocked
        : ChainMove.Prepare;
}
