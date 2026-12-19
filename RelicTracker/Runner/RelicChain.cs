namespace RelicTracker.Runner;

public enum ChainMove { Stage, Prepare, Finished, Blocked, Failed }

public static class RelicChain
{
    public static ChainMove Next(int nextTier, int tierCount, int? lastTier, bool lastFailed, bool prepared) =>
        lastFailed ? ChainMove.Failed
        : nextTier >= tierCount ? ChainMove.Finished
        : lastTier != nextTier ? ChainMove.Stage
        : prepared ? ChainMove.Blocked
        : ChainMove.Prepare;
}
