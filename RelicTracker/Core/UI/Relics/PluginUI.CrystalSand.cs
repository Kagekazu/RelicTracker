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
    private static readonly (uint Item, uint Quantity)[] SandCost = [(SuperiorEnchantedInk, 5), (ThavnairianMist, 5)];

    private static bool CanTradeSand => KnightshopperIpc.IsReady && QuestionableIpc.IsReady && MissingForTalk() is null;

    private static uint SandCostMissing(uint item, uint sandMissing) =>
        SandCost.Where(cost => cost.Item == item).Select(cost => (sandMissing + SandTrade.SandPerTrade - 1) / SandTrade.SandPerTrade * cost.Quantity).FirstOrDefault()
            is var need && need > GetOnCharacterItemCount(item) ? need - GetOnCharacterItemCount(item) : 0;

    private static IEnumerable<StepItem> SandPurchases(uint sandMissing) => SandCost
        .Select(cost => (cost.Item, Missing: SandCostMissing(cost.Item, sandMissing)))
        .Where(cost => cost.Missing > 0)
        .Select(cost => new StepItem(ItemDisplayNames.Resolve(cost.Item), null, cost.Missing, 0, 0, true, Obtain: "buy", ObtainVia: MaterialVia.Tomestones, ItemId: cost.Item, ItemIds: [cost.Item]));

    private void PlanAnimaGrowth(RelicLine line, string stepName, int slot, List<StepAction> turnIn, List<ManualStep> manual)
    {
        AddWear(line.RelicId(slot, line.Steps.IndexOf(stepName) - 1), line.JobList[slot], turnIn);
        turnIn.Add(QuestAction(DreamFulfilled, RelicsStrings.RunnerDoQuest, () => QuestSequence(DreamFulfilled) >= AtUlan, true));
        turnIn.Add(SandAction(() => StepItemRemaining(line, stepName, slot, CrystalSand)));
        manual.Add(RelicsStrings.AnimaFosterGrowth);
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
            () => new TalkTrade(new GameTradeWorld(Ulan, Idyllshire, skipTalk: true), () => Environment.TickCount64,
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
