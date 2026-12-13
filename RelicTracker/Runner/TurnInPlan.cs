namespace RelicTracker.Runner;

// The part of a stage that uses up its materials: earlier quests first, then the quests that take materials, then the upgrade itself.
public sealed class TurnInPlan
{
    public List<StepAction> Unlock { get; } = [];

    public List<StepAction> HandIns { get; } = [];

    public List<StepAction> TurnIn { get; } = [];

    // Preparing a later stage runs none of it: its earlier quests include the turn-in the player is stuck on.
    // Returns whether a turn-in was held back for missing materials.
    public bool Hold(bool withTurnIn, bool materialsMissing)
    {
        if (withTurnIn && !materialsMissing)
        {
            return false;
        }

        var held = withTurnIn && HandIns.Count + TurnIn.Count > 0;
        HandIns.Clear();
        TurnIn.Clear();
        if (!withTurnIn)
        {
            Unlock.Clear();
        }

        return held;
    }
}
