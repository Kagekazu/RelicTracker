using ECommons;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Callback = ECommons.Automation.Callback;

namespace RelicTracker.Runner;

// AgentAWGrowthFragTrade: IDA 0x140F25390 (callbacks), 0x140F25FB0 (rows), game 2026.11.25.
public static unsafe class GameSandWindow
{
    private const AgentId Agent = (AgentId)151;
    private const int Rows = 40;
    private const int RowSize = 120;
    private const int RowCosts = 24;
    private const int CostSize = 12;
    private const int CostsPerRow = 8;
    private const int SelectedRow = 1960;
    private const int SelectedTrades = 1964;
    private const int TradeState = 1976;
    private const int RowCount = 2000;
    private const int MaxRows = 16;

    public static bool IsOpen => TryGet(out _, out _);

    public static bool Shows(int row, int trades) => TryGet(out _, out var agent) && *(int*)(agent + SelectedRow) == row && *(int*)(agent + SelectedTrades) == trades;

    public static IReadOnlyList<IReadOnlyList<(uint Item, uint Quantity)>> Offers()
    {
        List<IReadOnlyList<(uint, uint)>> offers = [];
        if (TryGet(out _, out var agent))
        {
            for (var row = 0; row < Math.Min(*(int*)(agent + RowCount), MaxRows); row++)
            {
                List<(uint, uint)> costs = [];
                for (var cost = 0; cost < CostsPerRow; cost++)
                {
                    var entry = (uint*)(agent + Rows + (row * RowSize) + RowCosts + (cost * CostSize));
                    if (entry[0] != 0)
                    {
                        costs.Add((entry[0], entry[1]));
                    }
                }

                offers.Add(costs);
            }
        }

        return offers;
    }

    public static void Advance(int row, int trades)
    {
        if (TryGet(out var addon, out var agent) && *(int*)(agent + TradeState) == 0)
        {
            var (move, value) = SandTrade.Next(row, trades, *(int*)(agent + SelectedRow), *(int*)(agent + SelectedTrades));
            Callback.Fire(addon, true, (int)move, value);
        }
    }

    public static void Close()
    {
        if (TryGet(out var addon, out _))
        {
            Callback.Fire(addon, true, -1);
        }
    }

    private static bool TryGet(out AtkUnitBase* addon, out byte* agent)
    {
        agent = (byte*)AgentModule.Instance()->GetAgentByInternalId(Agent);
        return GenericHelpers.TryGetAddonByName("AWGrowthFragTrade", out addon) && GenericHelpers.IsAddonReady(addon) && agent != null;
    }
}
