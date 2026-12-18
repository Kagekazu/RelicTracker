using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Maps;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const uint Alexandrite = 7883;
    private const uint MysteriousMap = 7884;
    private const uint MysteriousMapRank = 6;
    private const uint MapPoetics = 75;
    private const uint Auriana = 1008119;
    private const uint MapExchangeTalk = 721068;
    private const string MapScript = "custom/001/CmnDefRelicWeapon030GetTreasureMap_00172";
    // The script's question and its Yes line; the coffer's own question is an Addon row.
    private const uint MapQuestionRow = 1;
    private const uint MapYesRow = 2;
    private const uint CofferQuestionAddon = 8105;
    private const uint DecipherQuest = 1211;

    private void PlanAlexandrite(StepItem item, string job, Func<bool> done, List<StepAction> farms, List<string> manual)
    {
        var what = $"{item.Need - item.Owned:N0} × {item.Name}";
        var missing = !BossModIpc.IsReady ? "Boss Mod" : MissingForTalk();
        if (missing is not null)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, Loc.Format(RelicsStrings.RunnerDigMaps, what), missing));
            return;
        }

        if (!IsQuestDone(DecipherQuest + 65536u))
        {
            if (!QuestionableIpc.IsReady || !QuestionableIpc.HasPath(DecipherQuest))
            {
                manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, Loc.Format(RelicsStrings.RunnerDoQuest, QuestName(DecipherQuest)), "Questionable"));
                return;
            }

            farms.Add(QuestAction(DecipherQuest, RelicsStrings.RunnerDoQuest, () => IsQuestDone(DecipherQuest + 65536u)));
        }

        int rounds;
        farms.Add(RunAction(
            Loc.Format(RelicsStrings.RunnerDigMaps, what),
            () =>
            {
                rounds = 0;
                // Every action checks its own gain, so a round that finishes is progress.
                return new ProgressLoop(() => Environment.TickCount64, done, () => rounds, PlanRound);
            },
            done,
            LoopOutcome,
            loop => $"{loop.CurrentLabel} ({GetOnCharacterItemCount(Alexandrite):N0} / {item.Need:N0} × {item.Name})"));

        (List<StepAction> Actions, List<string> Manual) PlanRound()
        {
            rounds++;
            List<StepAction> actions = [];
            var rank = GameMapWorld.ActiveRank;
            if (rank is not (0 or MysteriousMapRank))
            {
                return (actions, [RelicsStrings.MapOtherActive]);
            }

            if (rank == 0 && GetOnCharacterItemCount(MysteriousMap) == 0 && !GameMapWorld.CofferLeftBehind)
            {
                if (PoeticsHeld() >= MapPoetics)
                {
                    actions.Add(StartsWithBagSpace(BuyMapAction()));
                }
                else if (!PlanTomestoneRun(PoeticsTomestone, actions))
                {
                    return (actions, [Loc.Format(RelicsStrings.RunnerNeedTomestones, MapPoetics - PoeticsHeld(), TomestoneName(PoeticsTomestone), ItemDisplayNames.Resolve(MysteriousMap))]);
                }

                return (actions, []);
            }

            if (!IsOnJob(job))
            {
                if (GearsetFor(job) is not (var gearset and >= 0))
                {
                    return (actions, [Loc.Format(RelicsStrings.RunnerNoGearsetFor, GameText.Job(job))]);
                }

                actions.Add(SwitchJobAction(job, gearset));
            }

            AddRepair(actions);
            actions.Add(StartsWithBagSpace(HuntAction()));
            return (actions, []);
        }
    }

    private static StepAction BuyMapAction()
    {
        var exchange = SheetText<Lumina.Excel.Sheets.CustomTalk>(MapExchangeTalk, row => row.MainOption);
        var yes = ScriptRow(MapScript, MapYesRow);
        var question = ScriptRow(MapScript, MapQuestionRow);
        static bool Received() => GetOnCharacterItemCount(MysteriousMap) > 0;
        var purchase = RunAction(
            Loc.Format(RelicsStrings.RunnerTradeFor, ItemDisplayNames.Resolve(MysteriousMap)),
            () => new TalkTrade(new GameTradeWorld(Auriana, MorDhona, skipTalk: true), () => Environment.TickCount64,
                entry => string.Equals(entry, exchange, StringComparison.OrdinalIgnoreCase) || (yes is { } line && TextMatches(line, entry)),
                string.Empty, shown => TextMatches(question!.Value, shown), Received),
            Received,
            run => TalkFailureText(run, string.Empty));
        return exchange.Length == 0 || question is null ? purchase with { Start = () => Loc.Format(RelicsStrings.TradeNoMenuEntry, string.Empty) } : purchase;
    }

    private static StepAction HuntAction()
    {
        MapHunt? run = null;
        return RunAction(
            RelicsStrings.RunnerDigMap,
            () => run = new MapHunt(new GameMapWorld(MysteriousMap, MysteriousMapRank, () => GetOnCharacterItemCount(Alexandrite), IsCofferQuestion), () => Environment.TickCount64),
            () => run is { Finished: true, Failure: MapFailure.None },
            MapFailureText);

        static bool IsCofferQuestion(string shown) =>
            Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Addon>().GetRowOrDefault(CofferQuestionAddon)?.Text is { } question && TextMatches(question, shown);
    }

    private static string? MapFailureText(MapHunt run) => run.Failure switch
    {
        MapFailure.Died => RelicsStrings.FarmStoppedYouDied,
        MapFailure.Decipher => RelicsStrings.MapCouldntDecipher,
        MapFailure.Travel => run.Detail ?? RelicsStrings.MapCouldntReachSpot,
        MapFailure.Dig => RelicsStrings.MapNoCoffer,
        MapFailure.Fighting => run.Detail ?? RelicsStrings.FarmBossModRefused,
        MapFailure.FightTooLong => RelicsStrings.MapFightTooLong,
        MapFailure.Question => Loc.Format(RelicsStrings.TradeGameAsked, run.Detail ?? string.Empty),
        MapFailure.Coffer => RelicsStrings.MapCofferStayedShut,
        _ => null,
    };
}
