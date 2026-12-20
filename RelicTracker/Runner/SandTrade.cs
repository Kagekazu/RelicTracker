namespace RelicTracker.Runner;

public static class SandTrade
{
    public const int SandPerTrade = 2;
    public const int MaxTrades = 99;

    public enum Move { Select = 1, Amount = 2, Trade = 3 }

    public static int Trades(int sandMissing, IEnumerable<(int Held, int PerTrade)> costs) =>
        Math.Clamp(costs.Select(cost => cost.Held / cost.PerTrade).Append((sandMissing + SandPerTrade - 1) / SandPerTrade).Min(), 0, MaxTrades);

    public static int Find(IReadOnlyList<IReadOnlyList<(uint Item, uint Quantity)>> offers, IReadOnlyCollection<(uint Item, uint Quantity)> wanted)
    {
        for (var index = 0; index < offers.Count; index++)
        {
            if (offers[index].Count == wanted.Count && offers[index].All(wanted.Contains))
            {
                return index;
            }
        }

        return -1;
    }

    public static (Move Move, int Value) Next(int row, int trades, int selectedRow, int selectedTrades) =>
        selectedRow != row ? (Move.Select, row)
        : selectedTrades != trades ? (Move.Amount, trades)
        : (Move.Trade, 0);
}
