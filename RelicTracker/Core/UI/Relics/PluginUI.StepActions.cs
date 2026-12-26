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
    private const int TrialContentType = 4;
    private const int RaidContentType = 5;

    // "You cannot currently equip this item", "part of a registered gear set" and "trade a high-quality item"; melded materia is never given up.
    private static readonly uint[] HarmlessTradeQuestions = [2436, 17862, 102434];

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

    private static ManualStep NeedsPlugin(string task, string plugin) => new(Loc.Format(RelicsStrings.RunnerNeedsPlugin, task, plugin), plugin);

    private static string LoopOutcome(ProgressLoop loop) =>
        loop.Error ?? (loop.Manual.Count > 0 ? string.Join("\n", loop.Manual) : RelicsStrings.RunnerNoProgress);

    private static string? MissingForTalk() => !MappingTheRealmIpc.IsReady ? "MappingTheRealm" : null;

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

    private readonly record struct GatherTarget(uint Item, uint Amount, string What, Func<bool> IsDone);

    private static StepAction GatherAction(IReadOnlyList<GatherTarget> targets)
    {
        Dictionary<uint, (int Start, int Length)[]> windows = [];
        (uint Item, uint Total)[] totals = [];
        var gather = new StepAction(
            Loc.Format(RelicsStrings.RunnerGather, string.Join(", ", targets.Select(target => target.What))),
            () =>
            {
                GatherTarget[] left = [.. targets.Where(target => !target.IsDone())];
                totals = [.. left.Select(target => (target.Item, GetOnCharacterItemCount(target.Item) + target.Amount))];
                return GatherChillIpc.TryStartJob([.. left.Select(target => (target.Item, (int)target.Amount))], out var error) ? null : error;
            },
            GatherChillIpc.IsOwnJobActive,
            () => targets.All(target => target.IsDone()),
            GatherChillIpc.CancelOwnJob,
            null,
            GatherChillIpc.JobFailure,
            () => GatherStatus(NextWindows()));
        return AtHome(gather, () => targets.Any(target => !target.IsDone() && NodeTimes.NeedsHomeWorld(Svc.Data.Excel, target.Item)));

        (int Start, int Length)[] NextWindows()
        {
            List<(int Start, int Length)> next = [];
            foreach (var (item, _) in totals.Where(entry => GetOnCharacterItemCount(entry.Item) < entry.Total))
            {
                if (!windows.TryGetValue(item, out var times))
                {
                    windows[item] = times = NodeTimes.Of(Svc.Data.Excel, item);
                }

                if (times.Length == 0)
                {
                    return [];
                }

                next.AddRange(times);
            }

            return [.. next];
        }
    }

    private static StepAction[] GatherActions(IReadOnlyList<GatherTarget> targets) => targets.Count > 0 ? [GatherAction(targets)] : [];

    private static uint HomeWorld => Svc.Objects.LocalPlayer?.HomeWorld.RowId ?? 0;

    private static string WorldName(uint world) => SheetText<Lumina.Excel.Sheets.World>(world, row => row.Name);

    private static bool IsHome => Svc.Objects.LocalPlayer is { } player && player.CurrentWorld.RowId == player.HomeWorld.RowId;

    private static bool IsAway => HomeWorld != 0 && !IsHome;

    private static StepAction AtHome(StepAction action, Func<bool>? needed = null) => StepRunner.Wrap(() => Environment.TickCount64, action, runner =>
    {
        runner.Start("home", IsAway && needed?.Invoke() != false ? [TravelHomeAction(), action] : [action], []);
        return null;
    });

    private static StepAction TravelHomeAction()
    {
        var home = HomeWorld;
        return new(
            Loc.Format(RelicsStrings.RunnerTravelTo, WorldName(home)),
            () => MappingTheRealmIpc.TryVisitWorld(home, out var error) ? null : error,
            () => MappingTheRealmIpc.IsTravelling() || Svc.Objects.LocalPlayer is null || Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51],
            () => IsHome,
            MappingTheRealmIpc.StopOurs,
            null,
            MappingTheRealmIpc.RouteError,
            DrivesItself: true);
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

    private static StepAction FishAction(uint item, uint amount, string what, Func<bool> isDone, int minCollectability = 0) => new(
        Loc.Format(RelicsStrings.RunnerFish, what),
        () => WahToolsIpc.TryCatch(item, amount, minCollectability, out var error) ? null : error,
        WahToolsIpc.IsCatching,
        isDone,
        WahToolsIpc.StopOurs,
        WahToolsIpc.ReleaseIfOurs);

    private static void RunnerLog(string message) => Svc.Log.Information($"[Reliquary] {message}");

    // MappingTheRealm fails a teleport in combat and doesn't try it again, so the trip starts over after the fight.
    private static StepAction TravelAction(uint territory, Func<bool> skip)
    {
        var fought = false;
        bool Arrived() => skip() || Svc.ClientState.TerritoryType == territory;
        bool Busy()
        {
            if (MappingTheRealmIpc.IsTravelling())
            {
                return true;
            }

            if (Arrived() || MappingTheRealmIpc.RouteStopped)
            {
                return false;
            }

            if (Svc.Condition[ConditionFlag.InCombat])
            {
                return fought = true;
            }

            if (!fought)
            {
                return false;
            }

            fought = false;
            return MappingTheRealmIpc.TryTravelToTerritory(territory, out _);
        }

        return new(
            Loc.Format(RelicsStrings.RunnerTravelTo, ZoneName(territory)),
            () => MappingTheRealmIpc.TryTravelToTerritory(territory, out var error) ? null : error,
            Busy,
            Arrived,
            MappingTheRealmIpc.StopOurs,
            null,
            MappingTheRealmIpc.RouteError,
            DrivesItself: true);
    }

    private bool PlanDuty(uint content, uint territory, int level, int contentType, Func<bool> done, List<StepAction> actions, List<ManualStep> manual,
        int? jobLevel = null)
    {
        var name = DutyName(content);
        var unsynced = (jobLevel ?? Svc.Objects.LocalPlayer?.Level ?? 0) >= level + UnsyncedLevelMargin;
        var support = !unsynced && contentType == DungeonContentType
                      && Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.DawnContent>().Any(row => row.Content.RowId == content);
        var mode = !unsynced ? "Support" : contentType switch { TrialContentType => "Trial", RaidContentType => "Raid", _ => "Regular" };
        if (!AutoDutyIpc.IsReady || !AutoDutyIpc.HasPath(territory) || (!unsynced && !support))
        {
            manual.Add(!AutoDutyIpc.IsReady ? NeedsPlugin(name, "AutoDuty") : Loc.Format(RelicsStrings.ZodiacBookDungeonManual, name));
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

    // AutoDuty 0.0.0.405 can loop on selecting a duty with a dash in its name; it still runs the duty once it pops.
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

    private StepAction TalkAction(StepTrade trade, StepTalk talk, uint fromWeapon, Func<bool> isDone, uint toWeapon = 0)
    {
        var mainOption = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.CustomTalk>().GetRowOrDefault(talk.CustomTalk)?.MainOption.ExtractText() ?? string.Empty;
        var weaponName = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(fromWeapon)?.Name.ExtractText() ?? string.Empty;
        // Jalzahn's recreation asks about the new weapon, the other trades about the old one.
        var asked = talk.Scene is null ? fromWeapon : toWeapon;
        var expected = ScriptQuestion(talk.Script, talk.Question ?? "YESNO_MESSAGE", asked, SheetText<Lumina.Excel.Sheets.Item>(asked, row => row.Name));
        Lumina.Text.ReadOnly.ReadOnlySeString[] scene = [.. (talk.Scene ?? []).Select(key => ScriptLine(talk.Script, key)).OfType<Lumina.Text.ReadOnly.ReadOnlySeString>()];
        var weaponLine = talk.Choice is { } choice && ScriptLine(talk.Script, choice) is { } template
            ? Svc.SeStringEvaluator.Evaluate(template, [toWeapon, fromWeapon]).ExtractText() : string.Empty;
        var isMenuEntry = talk.Option is not null
            ? ScriptOption(new ScriptMenu(talk.Script, talk.Option, talk.NotOptions))
            : entry => string.Equals(entry, mainOption, StringComparison.OrdinalIgnoreCase);
        return RunAction(
            Loc.Format(RelicsStrings.RunnerTalkTo, mainOption),
            () => new TalkTrade(new GameTradeWorld(trade.Npc, trade.Territory), MappingTheRealmIpc.TripClock, isMenuEntry, weaponName, expected, isDone,
                upgradeWeapon: fromWeapon, menuHandler: talk.CustomTalk, weaponLine: weaponLine, isSceneQuestion: question => scene.Any(line => TextMatches(line, question))),
            isDone,
            run => TalkFailureText(run, weaponName));
    }

    private static string? TalkFailureText(TalkTrade run, string weaponName) => run.Failure switch
    {
        TradeFailure.NoShopRow => Loc.Format(RelicsStrings.TalkRelicNotListed, weaponName),
        TradeFailure.HandInTimedOut => RelicsStrings.TalkDidntFinish,
        _ => TradeFailureText(run.Failure, run.Detail),
    };

    private StepAction TradeAction(StepTrade trade, ShopExchange exchange, Func<bool> isDone)
    {
        var shopName = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.SpecialShop>().GetRowOrDefault(exchange.Shop)?.Name.ToString() ?? string.Empty;
        var isMenuEntry = trade.Menu is { } menu ? ScriptOption(menu) : entry => string.Equals(entry, shopName, StringComparison.OrdinalIgnoreCase);
        return RunAction(
            Loc.Format(RelicsStrings.RunnerTradeFor, ItemDisplayNames.Resolve(exchange.Item)),
            () => new TradeExchange(new GameTradeWorld(trade.Npc, trade.Territory), MappingTheRealmIpc.TripClock, isMenuEntry, exchange.Item, isDone, isHarmless: IsHarmlessTradeQuestion,
                menuHandler: exchange.Shop),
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
        TradeFailure.MissingItem => Loc.Format(RelicsStrings.TradeMissingItem, ItemDisplayNames.Resolve(uint.TryParse(detail, out var item) ? item : 0)),
        TradeFailure.HandInTimedOut => RelicsStrings.TradeHandInDidntFinish,
        _ => null,
    };

    private StepAction FarmAction(string what, IReadOnlyList<(string Name, uint Zone)> drops, Func<IReadOnlyList<uint>> zonesLeft) => RunAction(
        Loc.Format(RelicsStrings.RunnerFarmFates, what),
        () => new FateFarm(new GameFateWorld(catalog.Farming!.EscortRule, Gear), MappingTheRealmIpc.TripClock, zonesLeft, log: RunnerLog),
        () => zonesLeft().Count == 0,
        FarmFailureText,
        farm => $"{FarmNow(farm)}\n{FateFarm.Overview(drops, farm.ZonesLeft, farm.CurrentZone, ZoneName(farm.CurrentZone))}");

    private static string FarmNow(FateFarm farm, string? waiting = null)
    {
        static string Fate(ushort id) => SheetText<Lumina.Excel.Sheets.Fate>(id, row => row.Name);
        var now = farm.Activity switch
        {
            FarmActivity.ToZone => Loc.Format(RelicsStrings.RunnerTravelTo, ZoneName(farm.CurrentZone)),
            FarmActivity.FightingOff => RelicsStrings.FarmFightingOff,
            FarmActivity.Repairing => RelicsStrings.RunnerRepair,
            FarmActivity.Starting => Loc.Format(RelicsStrings.FarmStartingFate, Fate(farm.CurrentFate)),
            FarmActivity.ToFate => Loc.Format(RelicsStrings.RunnerTravelTo, Fate(farm.CurrentFate)),
            FarmActivity.Fighting => Loc.Format(RelicsStrings.FarmFightingIn, Fate(farm.CurrentFate)),
            _ => farm.MsUntilNextZone is { } wait ? Loc.Format(waiting ?? RelicsStrings.FarmWaitingNextZone, $"{TimeSpan.FromMilliseconds(wait):m\\:ss}") : RelicsStrings.FarmWaiting,
        };
        var skipped = farm.LeftAlone is var (id, why) ? "\n· " + Loc.Format(why switch
        {
            FateSkip.QuestOnly => RelicsStrings.FarmSkipsQuest,
            FateSkip.BossOrEscort => RelicsStrings.FarmSkipsBoss,
            FateSkip.TooHigh => RelicsStrings.FarmSkipsLevel,
            FateSkip.AlmostOver => RelicsStrings.FarmSkipsEnding,
            _ => RelicsStrings.FarmSkipsFailed,
        }, Fate(id)) : string.Empty;
        return $"{StatusSplit.Arrow} {now}{skipped}";
    }

    private static string? FarmFailureText(FateFarm farm) => farm.Failure switch
    {
        FarmFailure.Died => RelicsStrings.FarmStoppedYouDied,
        FarmFailure.Duty => RelicsStrings.FarmStoppedForDuty,
        FarmFailure.Travel => farm.Detail ?? RelicsStrings.TradeCouldntReachNpc,
        FarmFailure.Fighting => farm.Detail ?? RelicsStrings.FarmBossModRefused,
        _ => null,
    };

    private StepAction OccultAction(uint horn, uint quest, uint[] items, string itemNames, Func<bool> isDone)
    {
        var occult = catalog.Farming!.Occult.Values.First(entry => entry.Territory == horn && entry.Quest == quest);
        uint[] fates = [.. catalog.Farming.Occult.Where(entry => items.Contains(entry.Key)).SelectMany(entry => entry.Value.Fates).Distinct()];
        uint[] encounters = [.. catalog.Farming.Occult.Where(entry => items.Contains(entry.Key)).SelectMany(entry => entry.Value.CriticalEncounters).Distinct()];
        return OccultRun(occult, fates, encounters, Loc.Format(RelicsStrings.RunnerFarmOccult, itemNames), isDone);
    }

    private static StepAction OccultRun(OccultFarmItem occult, uint[] fates, uint[] encounters, string label, Func<bool> isDone, OccultVisits? visits = null)
    {
        var horn = occult.Territory;
        var content = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.ContentFinderCondition>().GetRowOrDefault(occult.Content)?.Name.ExtractText() ?? string.Empty;
        var yes = ScriptLine(JeffroyScript, "A1_000_005")?.ExtractText().Trim() ?? string.Empty;
        var farm = RunAction(
            label,
            () => new OccultFarm(new GameOccultWorld(occult.Quest, occult.Content, fates, encounters), () => Environment.TickCount64, horn,
                () => new TalkTrade(new GameTradeWorld(Jeffroy, PhantomVillage), MappingTheRealmIpc.TripClock,
                    entry => entry.Contains(content, StringComparison.OrdinalIgnoreCase), yes, null,
                    () => Svc.Condition[ConditionFlag.InDutyQueue] || Svc.Condition[ConditionFlag.WaitingForDutyFinder] || Svc.ClientState.TerritoryType == horn),
                isDone, visits),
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
        OccultFailure.NoGain => RelicsStrings.OccultNothingGained,
        OccultFailure.OtherQueue => RelicsStrings.OccultAlreadyQueued,
        _ => null,
    };
}
