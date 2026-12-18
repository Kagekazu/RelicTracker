using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Leves;

namespace RelicTracker;

// Book leves: Reliquary takes each one at its levemete and, for the kinds it can fight, does and hands it in.
public sealed partial class PluginUI
{
    // leve/GuildLeveAssignment: Battlecraft row 1, the three companies 9-11, "Nothing." row 8, "Collect Reward." row 13.
    private const uint LeveMenuNothing = 8;
    private const uint LeveMenuReward = 13;
    private const uint HomePointWarning = 608;
    private static readonly uint[] SealCapWarnings = [4605, 4607]; // seals, seals and tomestones
    private const int LeveRotations = 3;

    private StepAction? LeveAction(uint leveId, Func<bool> counted, List<string> manual)
    {
        var steps = new LeveSteps(this);
        var doIt = steps.CanDo(leveId);
        var name = SheetText<Lumina.Excel.Sheets.Leve>(leveId, row => row.Name);
        if (!steps.CanTalk(leveId))
        {
            return null;
        }

        var notOffered = Loc.Format(RelicsStrings.LeveNotOffered, name);
        LeveQuest? quest = null;
        bool Skipped() => quest is { Finished: true, Failure: LeveQuestFailure.NotOffered };
        return new StepAction(
            Loc.Format(doIt ? RelicsStrings.RunnerDoLeve : RelicsStrings.RunnerAcceptLeve, name),
            () =>
            {
                quest = new LeveQuest(steps, leveId, LeveRotations);
                quest.Start();
                return null;
            },
            () =>
            {
                quest?.Update();
                if (Skipped() && !manual.Contains(notOffered))
                {
                    manual.Add(notOffered);
                }

                return quest is { Finished: false };
            },
            () => (doIt ? counted() : GameLeveBoard.Held(leveId)) || Skipped(),
            () => quest?.Abort(),
            WhyUnfinished: () => quest switch
            {
                { Failure: LeveQuestFailure.NoAllowance } => Loc.Format(RelicsStrings.LeveNoAllowance, name),
                { Failure: LeveQuestFailure.Step } => quest.Detail,
                { Failure: LeveQuestFailure.None, Finished: true } when doIt => Loc.Format(RelicsStrings.LeveNotCounted, name),
                _ => null,
            },
            Status: () => quest is { Finished: false, Filler: not 0 and var filler } && !GameLeveBoard.Held(leveId)
                ? Loc.Format(RelicsStrings.LeveRotating, SheetText<Lumina.Excel.Sheets.Leve>(filler, row => row.Name), name)
                : null,
            DrivesItself: true);
    }

    private sealed class LeveSteps(PluginUI ui) : ILeveSteps
    {
        private readonly Dictionary<uint, List<string>> offered = [];
        private readonly Dictionary<IRun, uint> runs = [];

        public bool CanAccept => GameLeveBoard.Allowances > 0 && GameLeveBoard.JournalRoom > 0;

        public bool Held(uint leve) => GameLeveBoard.Held(leve);

        public bool CanDo(uint leve) => GameLeveBoard.CanDo(leve) && BossModIpc.IsReady;

        public bool CanTalk(uint leve) => Category(leve) != 0 && Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Leve>().GetRowOrDefault(leve)?.LevelLevemete.ValueNullable is not null;

        public IRun Accept(uint leve, bool takeFiller)
        {
            var name = SheetText<Lumina.Excel.Sheets.Leve>(leve, row => row.Name);
            var category = Category(leve);
            var notOffered = false;
            var seen = false;
            uint filler = 0;
            var fillerName = string.Empty;
            offered.Remove(leve);
            string? PickLeve()
            {
                if (filler != 0)
                {
                    if (Held(filler) || GameLeveBoard.Offered().Contains(fillerName))
                    {
                        GameLeveBoard.Step(filler, fillerName);
                    }

                    return null;
                }

                var names = GameLeveBoard.Offered();
                if (GameLeveBoard.NotOffered(names, name, ref seen) && !notOffered)
                {
                    notOffered = true;
                    offered[leve] = names;
                    if (takeFiller && Offered(leve).FirstOrDefault(other => other != leve && CanDo(other) && !Held(other)) is var other and not 0)
                    {
                        (filler, fillerName) = (other, SheetText<Lumina.Excel.Sheets.Leve>(other, row => row.Name));
                        GameLeveBoard.Step(filler, fillerName);
                        return null;
                    }
                }

                if (seen && !names.Contains(name) && !Held(leve))
                {
                    return null;
                }

                GameLeveBoard.Step(leve, name);
                return null;
            }

            bool Leaving() => Held(leve) || (notOffered && (filler == 0 || Held(filler)));
            return Talk(leve, Leaving, entry => Leaving() ? MenuIs(LeveMenuNothing, entry) : MenuIs(category, entry), PickLeve)!;
        }

        public IReadOnlyList<uint> Offered(uint leve)
        {
            var levemete = Levemete(leve);
            var names = offered.GetValueOrDefault(leve) ?? [];
            return
            [
                .. Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Leve>()
                    .Where(row => Levemete(row.RowId) == levemete && names.Contains(row.Name.ExtractText()) && !GameLeveBoard.Guides(row.RowId))
                    .Select(row => row.RowId),
            ];
        }

        public IRun Run(uint leve)
        {
            var returnQuestions = Svc.Data.GetExcelSheet<ECommons.ExcelServices.Sheets.QuestDialogueText>(name: "leve/LeveDirector");
            var warning = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Addon>().GetRowOrDefault(HomePointWarning)?.Text;
            bool IsReturn(string question) => returnQuestions.Take(2).Any(row => TextMatches(row.Value, question));
            var run = new LeveRun(new GameLeveWorld(leve, question => warning is { } text && TextMatches(text, question), IsReturn), () => Environment.TickCount64, ui.config.LeveRetries,
                message => RunnerLog($"Leve {leve}: {message}"));
            runs[run] = leve;
            return run;
        }

        public IRun Collect(uint leve) =>
            Talk(leve, () => !Held(leve), entry => MenuIs(Held(leve) ? LeveMenuReward : LeveMenuNothing, entry), CompleteReward, IsSealCapWarning)!;

        private static string? CompleteReward()
        {
            GameLeveBoard.CompleteReward();
            return null;
        }

        public string? Why(IRun run)
        {
            return run switch
            {
                TalkTrade { Failure: not TradeFailure.None } talk => TalkFailureText(talk, string.Empty),
                LeveRun { Failure: not LeveFailure.None } leve => LeveFailureText(leve, SheetText<Lumina.Excel.Sheets.Leve>(runs.GetValueOrDefault(leve), row => row.Name)),
                _ => null,
            };
        }

        private static string? LeveFailureText(LeveRun run, string name) => run.Failure switch
        {
            LeveFailure.NotHeld => Loc.Format(RelicsStrings.LeveGone, name),
            LeveFailure.Start => Loc.Format(RelicsStrings.LeveDidntStart, name),
            LeveFailure.Died => Loc.Format(RelicsStrings.LeveDied, name),
            LeveFailure.Failed => Loc.Format(RelicsStrings.LeveFailed, name, run.FailedAttempts),
            LeveFailure.Travel => TradeFailureText(TradeFailure.Travel, run.Detail),
            _ => run.Detail,
        };

        // Levemete menu row for the leve's kind: Battlecraft, or the Maelstrom / Twin Adder / Immortal Flames leves.
        private static uint Category(uint leve) => Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Leve>().GetRowOrDefault(leve)?.LeveAssignmentType.RowId switch
        {
            1 => 1,
            13 => 9,
            14 => 10,
            15 => 11,
            _ => 0,
        };

        private static uint? Levemete(uint leve) => Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Leve>().GetRowOrDefault(leve)?.LevelLevemete.ValueNullable?.Object.RowId;

        private static bool MenuIs(uint row, string entry) =>
            Svc.Data.GetExcelSheet<ECommons.ExcelServices.Sheets.QuestDialogueText>(name: "leve/GuildLeveAssignment").GetRowOrDefault(row) is { } text
            && TextMatches(text.Value, entry);

        // The hand-in asks before reward seals or tomestones over the cap are lost; the leve still has to be handed in.
        private static bool IsSealCapWarning(string question) =>
            SealCapWarnings.Any(row => Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Addon>().GetRowOrDefault(row)?.Text is { } text && TextMatches(text, question));

        private static TalkTrade? Talk(uint leve, Func<bool> leaving, Func<string, bool> isMenuEntry, Func<string?>? window = null, Func<string, bool>? question = null) =>
            Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Leve>().GetRowOrDefault(leve)?.LevelLevemete.ValueNullable is { } levemete
                ? new TalkTrade(new GameTradeWorld(levemete.Object.RowId, levemete.Territory.RowId, skipTalk: true), () => Environment.TickCount64,
                    isMenuEntry, string.Empty, question, () => leaving() && GameLeveBoard.Closed, window: window)
                : null;
    }
}
