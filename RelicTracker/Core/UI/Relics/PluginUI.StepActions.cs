using Dalamud.Game.ClientState.Conditions;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Fates;
using RelicTracker.Runner.Occult;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const uint PhantomVillage = 1278;
    private const uint Jeffroy = 1053611;
    private const string JeffroyScript = "custom/009/CtsMkdEntrance_00929";
    private const int UnsyncedLevelMargin = 20;
    private const int DungeonContentType = 2;
    private const int TravelRetries = 2;
    private const long TravelRetryMs = 3_000;
    private const int TrialContentType = 4;
    private const int RaidContentType = 5;

    // "You cannot currently equip this item" (another class is fine) and "trade a high-quality item". Melded materia is never given up.
    private static readonly uint[] HarmlessTradeQuestions = [2436, 102434];

    private static StepAction RunAction<T>(string label, Func<T> create, Func<bool> isDone, Func<T, string?> why, Func<T, string?>? status = null) where T : class, IRun
    {
        T? run = null;
        return new(
            label,
            () =>
            {
                run = create();
                run.Start();
                return null;
            },
            () =>
            {
                run?.Update();
                return run is { Finished: false };
            },
            isDone,
            () => run?.Abort(),
            null,
            () => run is null ? null : why(run),
            () => run is null ? null : status?.Invoke(run),
            DrivesItself: true);
    }

    private static string LoopOutcome(ProgressLoop loop) =>
        loop.Error ?? (loop.Manual.Count > 0 ? string.Join("\n", loop.Manual) : RelicsStrings.RunnerNoProgress);

    // Walking to an NPC and talking to it.
    private static string? MissingForTalk() => !MappingTheRealmIpc.IsReady ? "MappingTheRealm" : !TextAdvanceIpc.IsEnabled ? "TextAdvance" : null;

    // Whether a quest can be accepted is checked when it starts: the quests before it unlock it.
    // Taking TextAdvance's external control here would lock Questionable out of it and stall the quest.
    private static StepAction QuestAction(uint questId, string label, Func<bool> isDone, bool stopWhenDone = false)
    {
        var name = QuestName(questId);
        return new(
            Loc.Format(label, name),
            () =>
            {
                if (!QuestionableIpc.CanStart(questId))
                {
                    return QuestionableIpc.LockedReason(questId) is { } why
                        ? Loc.Format(RelicsStrings.RunnerQuestNotUnlockedBecause, name, why)
                        : Loc.Format(RelicsStrings.RunnerQuestNotUnlocked, name);
                }

                return QuestionableIpc.TryStart(questId, out var error) ? null : error;
            },
            () =>
            {
                if (!QuestionableIpc.IsRunning())
                {
                    return false;
                }

                if (!stopWhenDone || !isDone() || ECommons.GenericHelpers.IsOccupied())
                {
                    return true;
                }

                QuestionableIpc.StopOurs();
                return false;
            },
            isDone,
            QuestionableIpc.StopOurs,
            QuestionableIpc.Finished,
            QuestionableIpc.StopReason);
    }

    private static StepAction GatherAction(uint item, uint amount, string what, Func<bool> isDone)
    {
        (int Start, int Length)[]? windows = null;
        return new(
            Loc.Format(RelicsStrings.RunnerGather, what),
            () => GatherChillIpc.TryStartJob(item, amount, out var error) ? null : error,
            GatherChillIpc.IsOwnJobActive,
            isDone,
            GatherChillIpc.CancelOwnJob,
            null,
            GatherChillIpc.JobFailure,
            () => GatherStatus(windows ??= NodeTimes.Of(Svc.Data.Excel, item)));
    }

    private static unsafe string? GatherStatus((int Start, int Length)[] windows)
    {
        var (gathered, wanted) = GatherChillIpc.JobProgress();
        if (wanted == 0)
        {
            return null;
        }

        var eorzeaMinutes = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance()->ClientTime.EorzeaTime / 60d;
        return NodeTimes.UntilOpen(windows, eorzeaMinutes) is { } wait && wait > TimeSpan.Zero
            ? Loc.Format(RelicsStrings.RunnerGatheredNextNode, gathered, wanted, $"{(int)wait.TotalMinutes}:{wait.Seconds:00}")
            : Loc.Format(RelicsStrings.RunnerGathered, gathered, wanted);
    }

    private static StepAction FishAction(uint item, uint amount, string what, Func<bool> isDone) => new(
        Loc.Format(RelicsStrings.RunnerFish, what),
        () => WahToolsIpc.TryCatch(item, amount, out var error) ? null : error,
        WahToolsIpc.IsCatching,
        isDone,
        WahToolsIpc.StopOurs,
        WahToolsIpc.ReleaseIfOurs);

    private static void RunnerLog(string message) => Svc.Log.Information($"[Reliquary] {message}");

    // A teleport the game refuses (combat, mounting, a FATE just ending) is tried again after the fight or a few seconds later.
    private static StepAction TravelAction(uint territory, Func<bool> skip)
    {
        var retries = 0;
        long retryAt = 0;
        bool Arrived() => skip() || Svc.ClientState.TerritoryType == territory;
        bool Busy()
        {
            if (MappingTheRealmIpc.IsTravelling())
            {
                retryAt = 0;
                return true;
            }

            if (Arrived())
            {
                return false;
            }

            if (Svc.Condition[ConditionFlag.InCombat])
            {
                retryAt = 0;
                return true;
            }

            if (retries >= TravelRetries)
            {
                return false;
            }

            var now = Environment.TickCount64;
            if (retryAt == 0)
            {
                retryAt = now + TravelRetryMs;
            }
            else if (now >= retryAt)
            {
                retries++;
                retryAt = 0;
                MappingTheRealmIpc.TryTravelToTerritory(territory, out _);
            }

            return true;
        }

        return new(
            Loc.Format(RelicsStrings.RunnerTravelTo, ZoneName(territory)),
            () => MappingTheRealmIpc.TryTravelToTerritory(territory, out var error) ? null : error,
            Busy,
            Arrived,
            MappingTheRealmIpc.StopOurs,
            null,
            MappingTheRealmIpc.RouteError);
    }

    // Unsynced (Regular, unrestricted party) when well over the dungeon's level; otherwise Duty Support where it exists.
    // ContentFinderCondition.ContentType: trials and raids have no Duty Support, so they only run unsynced.
    private bool PlanDuty(uint content, uint territory, int level, int contentType, Func<bool> done, List<StepAction> actions, List<string> manual)
    {
        var name = DutyName(content);
        var unsynced = (Svc.Objects.LocalPlayer?.Level ?? 0) >= level + UnsyncedLevelMargin;
        var support = !unsynced && contentType == DungeonContentType
                      && Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.DawnContent>().Any(row => row.Content.RowId == content);
        var mode = !unsynced ? "Support" : contentType switch { TrialContentType => "Trial", RaidContentType => "Raid", _ => "Regular" };
        if (!AutoDutyIpc.IsReady || !AutoDutyIpc.HasPath(territory) || (!unsynced && !support))
        {
            manual.Add(!AutoDutyIpc.IsReady ? Loc.Format(RelicsStrings.RunnerNeedsPlugin, name, "AutoDuty") : Loc.Format(RelicsStrings.ZodiacBookDungeonManual, name));
            return false;
        }

        AddRepair(actions);
        actions.Add(new(
            Loc.Format(RelicsStrings.RunnerBookDungeon, name),
            () => AutoDutyIpc.TryRun(territory, mode, unsynced, out var error) ? null : error,
            DutyBusy(() => false, unsynced ? new(() => Environment.TickCount64, LeavingDuty, InDutyQueue, () => QueueUnsynced(content)) : null),
            done,
            AutoDutyIpc.StopOurs));
        return true;
    }

    private static bool LeavingDuty() => Svc.Condition[ConditionFlag.BoundByDuty] || Svc.Condition[ConditionFlag.BetweenAreas];

    private static bool InDutyQueue() => Svc.Condition[ConditionFlag.InDutyQueue] || Svc.Condition[ConditionFlag.WaitingForDutyFinder];

    // AutoDuty can loop on selecting a duty (0.0.0.405: names with a dash); it still accepts the pop and runs the duty from there.
    private static unsafe void QueueUnsynced(uint content)
    {
        var finder = FFXIVClientStructs.FFXIV.Client.Game.UI.ContentsFinder.Instance();
        if (finder == null || Svc.Condition[ConditionFlag.InCombat] || ECommons.GenericHelpers.IsOccupied())
        {
            return;
        }

        RunnerLog($"AutoDuty hasn't queued duty {content}, queueing it");
        finder->IsUnrestrictedParty = true;
        finder->QueueInfo.QueueDuties(&content, 1);
    }

    // AutoDuty reports stopped before the player is out; job changes and the next duty are refused until then.
    private static Func<bool> DutyBusy(Func<bool> stillWaiting, QueueBackup? queue = null)
    {
        long? stoppedAt = null;
        return () =>
        {
            if (AutoDutyIpc.IsRunningOurs())
            {
                stoppedAt = null;
                queue?.Update();
                return true;
            }

            stoppedAt ??= Environment.TickCount64;
            return (LeavingDuty() || stillWaiting()) && Environment.TickCount64 - stoppedAt < DutyExitMs;
        };
    }

    private StepAction TalkAction(StepTrade trade, StepTalk talk, uint fromWeapon, Func<bool> isDone)
    {
        var mainOption = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.CustomTalk>().GetRowOrDefault(talk.CustomTalk)?.MainOption.ExtractText() ?? string.Empty;
        var weaponName = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(fromWeapon)?.Name.ExtractText() ?? string.Empty;
        var expected = ScriptQuestion(talk.Script, talk.Question ?? "YESNO_MESSAGE", weaponName);
        var isMenuEntry = talk.Option is not null
            ? ScriptOption(new ScriptMenu(talk.Script, talk.Option, talk.NotOptions))
            : entry => string.Equals(entry, mainOption, StringComparison.OrdinalIgnoreCase);
        return RunAction(
            Loc.Format(RelicsStrings.RunnerTalkTo, mainOption),
            () => new TalkTrade(new GameTradeWorld(trade.Npc, trade.Territory, skipTalk: true), () => Environment.TickCount64, isMenuEntry, weaponName, expected, isDone,
                confirmUpgrade: true),
            isDone,
            run => TalkFailureText(run, weaponName));
    }

    private static string? TalkFailureText(TalkTrade run, string weaponName) => run.Failure switch
    {
        TradeFailure.NoShopRow => Loc.Format(RelicsStrings.TalkRelicNotListed, weaponName),
        TradeFailure.HandInTimedOut => RelicsStrings.TalkDidntFinish,
        _ => TradeFailureText(run.Failure, run.Detail),
    };

    // The runner polls IsBusy every frame, so it also drives the trade.
    private StepAction TradeAction(StepTrade trade, ShopExchange exchange, Func<bool> isDone)
    {
        var shopName = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.SpecialShop>().GetRowOrDefault(exchange.Shop)?.Name.ToString() ?? string.Empty;
        var isMenuEntry = trade.Menu is { } menu ? ScriptOption(menu) : entry => string.Equals(entry, shopName, StringComparison.OrdinalIgnoreCase);
        return RunAction(
            Loc.Format(RelicsStrings.RunnerTradeFor, ItemDisplayNames.Resolve(exchange.Item)),
            () => new TradeExchange(new GameTradeWorld(trade.Npc, trade.Territory), () => Environment.TickCount64, isMenuEntry, exchange.Item, isDone, isHarmless: IsHarmlessTradeQuestion),
            isDone,
            run => TradeFailureText(run.Failure, run.Detail));
    }

    private static bool IsHarmlessTradeQuestion(string shown)
    {
        var sheet = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Addon>();
        return HarmlessTradeQuestions.Any(row => sheet.GetRowOrDefault(row)?.Text is { } question && TextMatches(question, shown));
    }

    private static string? TradeFailureText(TradeFailure failure, string? detail) => failure switch
    {
        TradeFailure.Travel => detail ?? RelicsStrings.TradeCouldntReachNpc,
        TradeFailure.NoNpc => RelicsStrings.TradeNpcDidntAnswer,
        TradeFailure.NoMenuEntry => Loc.Format(RelicsStrings.TradeNoMenuEntry, detail ?? string.Empty),
        TradeFailure.NoShopRow => RelicsStrings.TradeItemNotInShop,
        TradeFailure.WrongItem => RelicsStrings.TradeWrongItemCancelled,
        TradeFailure.Question => Loc.Format(RelicsStrings.TradeGameAsked, detail ?? string.Empty),
        TradeFailure.NoHandIn or TradeFailure.HandInTimedOut when TextAdvanceIpc.IsPaused() => RelicsStrings.TradeTextAdvancePaused,
        TradeFailure.NoHandIn => RelicsStrings.TradeTextAdvanceBusy,
        TradeFailure.HandInTimedOut => RelicsStrings.TradeHandInDidntFinish,
        _ => null,
    };

    private StepAction FarmAction(string what, IReadOnlyList<(string Name, uint Zone)> drops, Func<IReadOnlyList<uint>> zonesLeft) => RunAction(
        Loc.Format(RelicsStrings.RunnerFarmFates, what),
        () => new FateFarm(new GameFateWorld(catalog.Farming!.EscortRule, Gear), () => Environment.TickCount64, zonesLeft, log: RunnerLog),
        () => zonesLeft().Count == 0,
        FarmFailureText,
        farm => FateFarm.Overview(drops, farm.ZonesLeft, farm.CurrentZone, ZoneName(farm.CurrentZone)));

    private static string? FarmFailureText(FateFarm farm) => farm.Failure switch
    {
        FarmFailure.Died => RelicsStrings.FarmStoppedYouDied,
        FarmFailure.Duty => RelicsStrings.FarmStoppedForDuty,
        FarmFailure.Travel => farm.Detail ?? RelicsStrings.TradeCouldntReachNpc,
        FarmFailure.Fighting => farm.Detail ?? RelicsStrings.FarmBossModRefused,
        _ => null,
    };

    // The Horns are queued for at Jeffroy in the Phantom Village: his menu names the content, then a Yes./No. menu confirms.
    private StepAction OccultAction(uint horn, uint quest, uint[] items, string itemNames, Func<bool> isDone)
    {
        var occult = catalog.Farming!.Occult.Values.First(entry => entry.Territory == horn && entry.Quest == quest);
        uint[] fates = [.. catalog.Farming.Occult.Where(entry => items.Contains(entry.Key)).SelectMany(entry => entry.Value.Fates).Distinct()];
        uint[] encounters = [.. catalog.Farming.Occult.Where(entry => items.Contains(entry.Key)).SelectMany(entry => entry.Value.CriticalEncounters).Distinct()];
        var content = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.ContentFinderCondition>().GetRowOrDefault(occult.Content)?.Name.ExtractText() ?? string.Empty;
        var yes = ScriptLine(JeffroyScript, "A1_000_005")?.ExtractText().Trim() ?? string.Empty;
        var farm = RunAction(
            Loc.Format(RelicsStrings.RunnerFarmOccult, itemNames),
            () => new OccultFarm(new GameOccultWorld(quest, content, fates, encounters), () => Environment.TickCount64, horn,
                () => new TalkTrade(new GameTradeWorld(Jeffroy, PhantomVillage, skipTalk: true), () => Environment.TickCount64,
                    entry => entry.Contains(content, StringComparison.OrdinalIgnoreCase), yes, null,
                    () => Svc.Condition[ConditionFlag.InDutyQueue] || Svc.Condition[ConditionFlag.WaitingForDutyFinder] || Svc.ClientState.TerritoryType == horn),
                isDone),
            isDone,
            OccultFailureText);
        return content.Length == 0 || yes.Length == 0 ? farm with { Start = () => RelicsStrings.OccultCouldntQueue } : farm;
    }

    private static string? OccultFailureText(OccultFarm farm) => farm.Failure switch
    {
        OccultFailure.Quest => farm.Detail ?? RelicsStrings.OccultQuestNotAccepted,
        OccultFailure.Entry => farm.Detail ?? RelicsStrings.OccultCouldntQueue,
        OccultFailure.Queue => RelicsStrings.OccultQueueDidntPop,
        OccultFailure.Farm => farm.Detail ?? RelicsStrings.OccultBocchiStopped,
        OccultFailure.OtherQueue => RelicsStrings.OccultAlreadyQueued,
        _ => null,
    };
}
