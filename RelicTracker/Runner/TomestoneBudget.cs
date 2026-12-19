namespace RelicTracker.Runner;

public static class TomestoneBudget
{
    public const uint Cap = 2_000;
    private const uint Praetorium = 1044;

    public static IEnumerable<TomestoneDuty> InOrder(IEnumerable<TomestoneDuty> duties, uint chosen, bool skipsCutscenes) =>
        duties.OrderByDescending(duty => duty.Content == chosen)
            .ThenByDescending(duty => duty.Reward)
            .ThenByDescending(duty => skipsCutscenes && duty.Territory == Praetorium);

    public static bool ShouldFarm(uint held, uint owed, uint reward) => held < owed && held + reward <= Cap;

    public static uint RunsLeft(uint held, uint owed, uint reward) => held >= owed || reward == 0 ? 0 : (owed - held + reward - 1) / reward;

    // Buying lowers `held` and `owed` by the same amount, so what is left to pay weighs double.
    public static int Progress(uint held, uint owed) => (int)held - (2 * (int)owed);

    public static List<(uint ItemId, uint Amount)> Affordable(IEnumerable<(uint ItemId, uint Missing, uint Cost)> wanted, uint held)
    {
        List<(uint ItemId, uint Amount)> result = [];
        foreach (var (itemId, missing, cost) in wanted)
        {
            var amount = cost == 0 ? 0 : Math.Min(missing, held / cost);
            if (amount > 0)
            {
                held -= amount * cost;
                result.Add((itemId, amount));
            }
        }

        return result;
    }
}
