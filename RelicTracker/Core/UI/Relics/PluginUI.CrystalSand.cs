using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using RelicTracker.Framework;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const uint CrystalSand = 15841;
    private const uint Umbrite = 15840;
    private const uint ThavnairianMist = 6268;
    private const uint Ulan = 1017108;
    private const uint Idyllshire = 478;
    private const uint DreamFulfilled = 2328;
    private const byte AtUlan = 2;
    private const string DreamScript = "quest/023/JobRel300_02328";
    private const string SandMenuLine = "A2_000_011";
    private const uint SandQuestionRow = 10376;
    private const string GrowthMenuLine = "A1_000_010";
    private const uint GrowthQuestionRow = 10390;
    private static readonly (uint Item, uint Quantity)[] SandCost = [(SuperiorEnchantedInk, 5), (ThavnairianMist, 5)];

    private static bool CanTradeSand => KnightshopperIpc.IsReady && QuestionableIpc.IsReady && MissingForTalk() is null;

    private static uint SandCostMissing(uint item, uint sandMissing) =>
        SandCost.Where(cost => cost.Item == item).Select(cost => (sandMissing + SandTrade.SandPerTrade - 1) / SandTrade.SandPerTrade * cost.Quantity).FirstOrDefault()
            is var need && need > GetOnCharacterItemCount(item) ? need - GetOnCharacterItemCount(item) : 0;

    private static IEnumerable<StepItem> SandPurchases(uint sandMissing) => SandCost
        .Select(cost => (cost.Item, Missing: SandCostMissing(cost.Item, sandMissing)))
        .Where(cost => cost.Missing > 0)
        .Select(cost => new StepItem(ItemDisplayNames.Resolve(cost.Item), null, cost.Missing, 0, 0, true, Obtain: "buy", ObtainVia: MaterialVia.Tomestones, ItemId: cost.Item, ItemIds: [cost.Item]));

    private bool PlanAnimaGrowth(RelicLine line, string stepName, int slot, List<StepAction> turnIn, List<ManualStep> manual)
    {
        AddWear(line.RelicId(slot, line.Steps.IndexOf(stepName) - 1), line.JobList[slot], turnIn);
        turnIn.Add(QuestAction(DreamFulfilled, RelicsStrings.RunnerDoQuest, () => QuestSequence(DreamFulfilled) >= AtUlan, true));
        turnIn.Add(SandAction(() => StepItemRemaining(line, stepName, slot, CrystalSand)));
        if (!AnimaProgress.IsReadable)
        {
            manual.Add(RelicsStrings.AnimaFosterGrowth);
            return false;
        }

        if (MissingForTalk() is { } missing)
        {
            manual.Add(NeedsPlugin(RelicsStrings.RunnerFosterGrowth, missing));
            return false;
        }

        static bool Allocated(int points) => QuestSequence(DreamFulfilled) == byte.MaxValue || AnimaProgress.Growth()?.Allocated >= points;
        turnIn.Add(GrowthAction(GrowthPlan.Half, () => Allocated(GrowthPlan.Half)));
        turnIn.Add(GrowthAction(AnimaProgress.GrowthCap, () => Allocated(AnimaProgress.GrowthCap)));
        turnIn.Add(GrowthAction(AnimaProgress.GrowthCap, () => QuestSequence(DreamFulfilled) == byte.MaxValue));
        return true;
    }

    // The window only takes sand for one half per visit, so each half is its own talk with Ulan.
    private StepAction GrowthAction(int goal, Func<bool> reached)
    {
        string? Window()
        {
            if (!GameGrowthWindow.IsOpen)
            {
                return null;
            }

            if (GameGrowthWindow.Read() is not { } state)
            {
                GameGrowthWindow.Close();
                return RelicsStrings.AnimaFosterGrowth;
            }

            var (move, index, value) = GrowthPlan.Next(state, config.RelicStats, goal);
            switch (move)
            {
                case GrowthMove.Wait:
                    return null;
                case GrowthMove.Close:
                    GameGrowthWindow.Close();
                    return null;
                case GrowthMove.Short:
                    GameGrowthWindow.Close();
                    return RelicsStrings.AnimaGrowthShort;
                default:
                    GameGrowthWindow.Do(move, index, value);
                    return null;
            }
        }

        bool IsOurAllocation(string shown) =>
            GameGrowthWindow.Read() is { } state && GrowthPlan.IsSet(state, config.RelicStats) && IsAddonText(GrowthQuestionRow, shown);
        bool Done() => reached() && !GameGrowthWindow.IsOpen;
        return RunAction(
            RelicsStrings.RunnerFosterGrowth,
            () => new TalkTrade(new GameTradeWorld(Ulan, Idyllshire), MappingTheRealmIpc.TripClock,
                ScriptOption(new ScriptMenu(DreamScript, GrowthMenuLine, [])), string.Empty, IsOurAllocation, Done, window: Window, menuHandler: DreamFulfilled + 65536u,
                progress: () => AnimaProgress.Growth() is var (allocated, treated) ? allocated + treated : 0),
            Done,
            run => run.Failure == TradeFailure.NoShopRow && run.Detail is { Length: > 0 } detail ? detail : TalkFailureText(run, string.Empty),
            _ => AnimaProgress.Growth() is var (allocated, treated) ? Loc.Format(RelicsStrings.AnimaGrowth, allocated, AnimaProgress.GrowthCap, treated) : null);
    }

    private static StepAction SandAction(Func<uint> sandMissing)
    {
        int Trades() => SandTrade.Trades((int)sandMissing(), SandCost.Select(cost => ((int)GetOnCharacterItemCount(cost.Item), (int)cost.Quantity)));
        var row = -1;
        var trades = 0;
        string? Window()
        {
            if (!GameSandWindow.IsOpen)
            {
                return null;
            }

            if (sandMissing() == 0)
            {
                GameSandWindow.Close();
                return null;
            }

            row = SandTrade.Find(GameSandWindow.Offers(), SandCost);
            trades = Trades();
            if (row < 0 || trades == 0)
            {
                GameSandWindow.Close();
                return RelicsStrings.SandNotOffered;
            }

            GameSandWindow.Advance(row, trades);
            return null;
        }

        bool IsOurTrade(string shown) =>
            row >= 0 && GameSandWindow.Shows(row, trades)
            && Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Addon>().GetRowOrDefault(SandQuestionRow)?.Text is { } question && TextMatches(question, shown);
        bool Done() => sandMissing() == 0 && !GameSandWindow.IsOpen;
        return RunAction(
            Loc.Format(RelicsStrings.RunnerTradeFor, ItemDisplayNames.Resolve(CrystalSand)),
            () => new TalkTrade(new GameTradeWorld(Ulan, Idyllshire), MappingTheRealmIpc.TripClock,
                ScriptOption(new ScriptMenu(DreamScript, SandMenuLine, [])), string.Empty, IsOurTrade, Done, window: Window, menuHandler: DreamFulfilled + 65536u),
            Done,
            run => run.Failure == TradeFailure.NoShopRow && run.Detail is { Length: > 0 } detail ? detail : TalkFailureText(run, string.Empty));
    }

    private static unsafe bool IsDreamQuestOf(Job job)
    {
        var manager = QuestManager.Instance();
        var quest = manager == null ? null : manager->GetQuestById((ushort)DreamFulfilled);
        return quest != null && quest->AcceptClassJob == (byte)job;
    }

    // Without this, sand and umbrite already turned into growth would be bought again.
    private static uint UsedOnGrowth(Job job, uint need) =>
        !IsDreamQuestOf(job) ? 0
        : QuestSequence(DreamFulfilled) == byte.MaxValue ? need
        : AnimaProgress.Growth() is var (allocated, treated) ? (uint)(need * Math.Min(allocated + treated, AnimaProgress.GrowthCap) / AnimaProgress.GrowthCap) : 0;
}
