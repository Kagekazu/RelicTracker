using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Leves;

namespace RelicTracker;

public sealed partial class PluginUI
{
    // leve/GuildLeveAssignment rows: Battlecraft 1, the companies 9-11, "Nothing." 8, "Collect Reward." 13.
    private const uint LeveMenuNothing = 8;
    private const uint LeveMenuReward = 13;
    private const uint HomePointWarning = 608;
    private static readonly uint[] SealCapWarnings = [4605, 4607]; // seals, seals and tomestones
    private const int LeveRotations = 3;

    private StepAction? LeveAction(uint leveId, Func<bool>? counted, List<ManualStep> manual)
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
            () => (doIt ? counted?.Invoke() ?? quest is { Finished: true, Failure: LeveQuestFailure.None } : GameLeveBoard.Held(leveId)) || Skipped(),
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

#if DEBUG
    internal void ForceLeve(uint leve)
    {
        List<ManualStep> manual = [];
        var problem = stepRunner.IsRunning ? "Another run is still going. Stop it first."
            : !MappingTheRealmIpc.IsReady || !BossModIpc.IsReady ? "MappingTheRealm and Boss Mod have to be on."
            : !GameLeveBoard.CanDo(leve) ? $"Reliquary can't do leve {leve}."
            : !GameLeveBoard.Held(leve) && LockedLeveQuest(leve) is { } quest ? $"The levemete isn't unlocked yet: {QuestName(quest)}."
            : null;
        if (problem is not null || LeveAction(leve, null, manual) is not { } action)
        {
            Svc.Chat.Print(problem ?? $"Leve {leve} has no levemete.", "Reliquary");
            return;
        }

        chainLine = null;
        stepRunnerTitle = action.Label;
        StartRun($"leve|{leve}", [action], manual);
    }
#endif

    private const uint LeveAssignmentHandler = 6;

    private static uint? LockedLeveQuest(uint leve)
    {
        var npc = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Leve>().GetRowOrDefault(leve)?.LevelLevemete.ValueNullable?.Object.RowId ?? 0;
        var assignments = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.GuildleveAssignment>();
        return Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.ENpcBase>().GetRowOrDefault(npc)?.ENpcData
            .Where(data => data.RowId >> 16 == LeveAssignmentHandler)
            .SelectMany(data => assignments.GetRowOrDefault(data.RowId)?.Quest.Select(quest => quest.RowId) ?? [])
            .Where(quest => quest > 65536u)
            .Select(quest => LeveUnlock.Missing(quest - 65536u, id => IsQuestDone(id + 65536u), id => QuestLinks(id).Before.All(before => IsQuestDone(before + 65536u))))
            .FirstOrDefault(quest => quest is not null);
    }

    private sealed class LeveSteps(PluginUI ui) : ILeveSteps
    {
        private readonly Dictionary<uint, List<uint>> offered = [];
        private readonly Dictionary<IRun, uint> runs = [];

        public bool CanAccept => GameLeveBoard.Allowances > 0 && GameLeveBoard.JournalRoom > 0;

        public bool Held(uint leve) => GameLeveBoard.Held(leve);

        public bool CanDo(uint leve) => GameLeveBoard.CanDo(leve) && BossModIpc.IsReady;

        public bool CanTalk(uint leve) => Category(leve) != 0 && Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Leve>().GetRowOrDefault(leve)?.LevelLevemete.ValueNullable is not null;

        public IRun Accept(uint leve, bool takeFiller)
        {
            var category = Category(leve);
            var notOffered = false;
            var seen = false;
            uint filler = 0;
            offered.Remove(leve);
            string? PickLeve()
            {
                if (filler != 0)
                {
                    if (Held(filler) || GameLeveBoard.Offered().Contains(filler))
                    {
                        GameLeveBoard.Step(filler);
                    }

                    return null;
                }

                var leves = GameLeveBoard.Offered();
                if (GameLeveBoard.NotOffered(leves, leve, ref seen) && !notOffered)
                {
                    notOffered = true;
                    offered[leve] = leves;
                    if (takeFiller && Offered(leve).FirstOrDefault(other => other != leve && CanDo(other) && !Held(other)) is var other and not 0)
                    {
                        filler = other;
                        GameLeveBoard.Step(filler);
                        return null;
                    }
                }

                if (seen && !leves.Contains(leve) && !Held(leve))
                {
                    return null;
                }

                GameLeveBoard.Step(leve);
                return null;
            }

            bool Leaving() => Held(leve) || (notOffered && (filler == 0 || Held(filler)));
            return Talk(leve, Leaving, entry => Leaving() ? MenuIs(LeveMenuNothing, entry) : MenuIs(category, entry), PickLeve)!;
        }

        public IReadOnlyList<uint> Offered(uint leve)
        {
            return [.. (offered.GetValueOrDefault(leve) ?? []).Where(other => !GameLeveBoard.Guides(other))];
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

        private static uint Category(uint leve) => Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Leve>().GetRowOrDefault(leve)?.LeveAssignmentType.RowId switch
        {
            1 => 1,
            13 => 9,
            14 => 10,
            15 => 11,
            _ => 0,
        };

        private static bool MenuIs(uint row, string entry) =>
            Svc.Data.GetExcelSheet<ECommons.ExcelServices.Sheets.QuestDialogueText>(name: "leve/GuildLeveAssignment").GetRowOrDefault(row) is { } text
            && TextMatches(text.Value, entry);

        // The hand-in asks before reward seals or tomestones over the cap are lost; the leve still has to be handed in.
        private static bool IsSealCapWarning(string question) =>
            SealCapWarnings.Any(row => Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Addon>().GetRowOrDefault(row)?.Text is { } text && TextMatches(text, question));

        private static TalkTrade? Talk(uint leve, Func<bool> leaving, Func<string, bool> isMenuEntry, Func<string?>? window = null, Func<string, bool>? question = null) =>
            Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Leve>().GetRowOrDefault(leve)?.LevelLevemete.ValueNullable is { } levemete
                ? new TalkTrade(new GameTradeWorld(levemete.Object.RowId, levemete.Territory.RowId), () => Environment.TickCount64,
                    isMenuEntry, string.Empty, question, () => leaving() && GameLeveBoard.Closed, window: window)
                : null;
    }
}
