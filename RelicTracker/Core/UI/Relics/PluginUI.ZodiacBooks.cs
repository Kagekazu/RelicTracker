using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using RelicTracker.Framework;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Fates;

namespace RelicTracker;

// Trials of the Braves (Animus): G'jusana sells the books, the Atma must be equipped to buy one and for its targets.
public sealed partial class PluginUI
{
    private const uint GJusana = 1006976;
    private const uint MorDhona = 156;
    private const uint PoeticsPerBook = 100;
    private const uint CurtanaAtma = 7824;
    private const string BookScript = "custom/001/CmnDefRelicWeapon025GetNote_00167";
    // GetNote's menu rows: categories Fire/Fall/Wind/Earth (3-6, PLD sword 9-12), PLD "swords" (7), the purchase yes/no (24).
    private static readonly uint[] CategoryRows = [3, 4, 5, 6];
    private static readonly uint[] SwordCategoryRows = [9, 10, 11, 12];
    private const uint SwordRow = 7;
    private const uint BuyQuestionRow = 24;
    private const uint HolyShieldAtma = 7833;
    private const int UnsyncedLevelMargin = 20;
    private const int DungeonContentType = 2;
    private const int TrialContentType = 4;
    private const int RaidContentType = 5;

    private StepAction BooksAction(uint atma, string job)
    {
        ProgressLoop? loop = null;
        return new(
            RelicsStrings.RunnerZodiacBooks,
            () =>
            {
                loop = new(() => Environment.TickCount64, () => ZodiacProgress.BooksComplete(atma), () => BookProgress(atma), () => PlanBookRound(atma, job));
                return null;
            },
            () =>
            {
                loop?.Update();
                return loop is { Finished: false };
            },
            () => ZodiacProgress.BooksComplete(atma),
            () => loop?.Abort(),
            null,
            () => LoopOutcome(loop),
            DrivesItself: true);
    }

    private static string? LoopOutcome(ProgressLoop? loop) =>
        loop is null ? null : loop.Error ?? (loop.Manual.Count > 0 ? string.Join("\n", loop.Manual) : RelicsStrings.RunnerNoProgress);

    private int BookProgress(uint atma)
    {
        var progress = ZodiacProgress.BooksDone(atma) * 100;
        if (ZodiacProgress.CurrentBook() is { } book)
        {
            // +1 for holding it: buying a book is progress too.
            progress += 1 + book.Kills + System.Numerics.BitOperations.PopCount(book.Objectives);
        }

        // Tomestones farmed for the next book are progress too, but never more than buying it.
        return (progress * 1_000) + (ZodiacProgress.CurrentBook() is null ? (int)Math.Min(PoeticsHeld(), PoeticsPerBook) : 0);
    }

    private (List<StepAction> Actions, List<string> Manual) PlanBookRound(uint atma, string job)
    {
        List<StepAction> actions = [];
        List<string> manual = [];
        if (ZodiacProgress.CurrentBook() is null && PoeticsHeld() < PoeticsPerBook && PlanTomestoneRun(PoeticsTomestone, actions))
        {
            return (actions, manual);
        }

        if (!PlanJobAndWeapon(job, atma, actions, manual))
        {
            return (actions, manual);
        }

        if (ZodiacProgress.CurrentBook() is not { } current)
        {
            if (BuyBookAction(atma, manual) is { } buy)
            {
                actions.Add(buy);
            }

            return (actions, manual);
        }

        if (!catalog.Books.TryGetValue(current.NoteId, out var book))
        {
            return (actions, manual);
        }

        if (current.RelicId != ZodiacProgress.RelicRow(atma))
        {
            manual.Add(Loc.Format(RelicsStrings.ZodiacBookOtherWeapon, SheetText<Lumina.Excel.Sheets.EventItem>(book.EventItem, row => row.Name)));
            return (actions, manual);
        }

        var bookName = SheetText<Lumina.Excel.Sheets.EventItem>(book.EventItem, row => row.Name);
        var objectivesLeft = false;
        for (var index = 0; index < book.Dungeons.Count; index++)
        {
            if (current.DungeonDone(index))
            {
                continue;
            }

            objectivesLeft = true;
            var bit = index;
            var dungeon = book.Dungeons[index];
            PlanDuty(dungeon.Content, dungeon.Territory, dungeon.Level, DungeonContentType, () => ZodiacProgress.CurrentBook()?.DungeonDone(bit) != false, actions, manual);
        }

        for (var index = 0; index < book.Leves.Count; index++)
        {
            if (!current.LeveDone(index))
            {
                objectivesLeft = true;
                var leve = book.Leves[index];
                manual.Add(Loc.Format(RelicsStrings.ZodiacBookLeve, SheetText<Lumina.Excel.Sheets.Leve>(leve.Leve, row => row.Name), ZoneName(leve.Territory)));
            }
        }

        for (var index = 0; index < book.Kills.Count; index++)
        {
            var kill = book.Kills[index];
            var left = kill.Count - current.KillsBySlot[index];
            if (left <= 0)
            {
                continue;
            }

            objectivesLeft = true;
            var slot = index;
            var mob = SheetText<Lumina.Excel.Sheets.BNpcName>(kill.BNpcName, row => row.Singular);
            if (!WahToolsIpc.IsReady || !MappingTheRealmIpc.IsReady)
            {
                manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, Loc.Format(RelicsStrings.RunnerBookKill, mob, left), !WahToolsIpc.IsReady ? "WahTools" : "MappingTheRealm"));
                continue;
            }

            bool killed() => ZodiacProgress.CurrentBook() is not { } now || now.KillsBySlot[slot] >= kill.Count;
            var hunted = false;
            actions.Add(TravelAction(kill.Territories[0], killed));
            // WahTools counts its own kills; a hunt that ends short of the book's count ends the round, not the loop.
            actions.Add(new(
                Loc.Format(RelicsStrings.RunnerBookKill, mob, left),
                () =>
                {
                    hunted = true;
                    return WahToolsIpc.TryHunt(kill.BNpcName, left, out var error) ? null : error;
                },
                WahToolsIpc.IsHunting,
                () => killed() || (hunted && !WahToolsIpc.IsHunting()),
                WahToolsIpc.StopOurHunt));
        }

        List<BookFate> fates = [.. book.Fates.Where((_, index) => !current.FateDone(index))];
        if (fates.Count > 0)
        {
            objectivesLeft = true;
            if (BossModIpc.IsReady && MappingTheRealmIpc.IsReady)
            {
                actions.Add(BookFatesAction(fates, () => ZodiacProgress.CurrentBook() is not { } now
                    || book.Fates.Select((_, index) => index).All(now.FateDone)));
            }
            else
            {
                foreach (var fate in fates)
                {
                    manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, $"{SheetText<Lumina.Excel.Sheets.Fate>(fate.Fate, row => row.Name)} ({ZoneName(fate.Territory)})",
                        !BossModIpc.IsReady ? "Boss Mod" : "MappingTheRealm"));
                }
            }
        }

        // Normally the book completes by itself; if it stays held, opening it from Key Items makes the game finish it.
        if (!objectivesLeft)
        {
            manual.Add(Loc.Format(RelicsStrings.ZodiacOpenFinishedBook, bookName));
        }

        return (actions, manual);
    }

    // Equipping another class's weapon would drop the job, so the gearset comes first.
    private static bool PlanJobAndWeapon(string job, uint weapon, List<StepAction> actions, List<string> manual)
    {
        if (!string.Equals(EnglishJobs.Current, job, StringComparison.OrdinalIgnoreCase))
        {
            if (GearsetFor(job) is not (var gearset and >= 0))
            {
                manual.Add(Loc.Format(RelicsStrings.RunnerNoGearsetFor, GameText.Job(job)));
                return false;
            }

            actions.Add(SwitchJobAction(job, gearset));
        }

        if (Equipped(MainHand) != weapon)
        {
            actions.Add(EquipRelicAction(weapon));
        }

        return true;
    }

    private StepAction? BuyBookAction(uint atma, List<string> manual)
    {
        var paladin = atma == CurtanaAtma;
        var books = ZodiacProgress.Groups(atma) ?? [];
        var category = Enumerable.Range(0, books.Length).FirstOrDefault(index => ZodiacProgress.BooksInCategory(atma, index) < books[index], -1);
        if (category < 0)
        {
            return null;
        }

        if (!MappingTheRealmIpc.IsReady || !TextAdvanceIpc.IsEnabled)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, RelicsStrings.RunnerGetBook, !MappingTheRealmIpc.IsReady ? "MappingTheRealm" : "TextAdvance"));
            return null;
        }

        if (PoeticsHeld() < PoeticsPerBook)
        {
            manual.Add(RelicsStrings.ZodiacNeedPoetics);
            return null;
        }

        var exchange = SheetText<Lumina.Excel.Sheets.CustomTalk>(721063, row => row.MainOption);
        var categoryText = ScriptRow(BookScript, (paladin ? SwordCategoryRows : CategoryRows)[category]);
        var swordText = paladin ? ScriptRow(BookScript, SwordRow) : null;
        var question = ScriptRow(BookScript, BuyQuestionRow);
        if (exchange.Length == 0 || categoryText is null || question is null || (paladin && swordText is null))
        {
            manual.Add(RelicsStrings.RunnerGetBook);
            return null;
        }

        bool IsMenuEntry(string entry) =>
            string.Equals(entry, exchange, StringComparison.OrdinalIgnoreCase)
            || TextMatches(categoryText.Value, entry)
            || (swordText is { } sword && TextMatches(sword, entry));

        // Only while no book is held: the other yes/no here discards the held book.
        bool IsBuyQuestion(string shown) => ZodiacProgress.CurrentBook() is null && TextMatches(question.Value, shown);

        TalkTrade? run = null;
        return new(
            RelicsStrings.RunnerGetBook,
            () =>
            {
                run = new(new GameTradeWorld(GJusana, MorDhona, skipTalk: true), () => Environment.TickCount64,
                    IsMenuEntry, string.Empty, IsBuyQuestion, () => ZodiacProgress.CurrentBook() is not null);
                run.Start();
                return null;
            },
            () =>
            {
                run?.Update();
                return run is { Finished: false };
            },
            () => ZodiacProgress.CurrentBook() is not null,
            () => run?.Abort(),
            null,
            () => run is { Failure: not TradeFailure.None } failed ? TalkFailureText(failed.Failure, failed.Detail, string.Empty) : null,
            DrivesItself: true);
    }

    // Unsynced (Regular, unrestricted party) when well over the dungeon's level; otherwise Duty Support where it exists.
    // ContentFinderCondition.ContentType: trials and raids have no Duty Support, so they only run unsynced.
    private static bool PlanDuty(uint content, uint territory, int level, int contentType, Func<bool> done, List<StepAction> actions, List<string> manual)
    {
        var name = SheetText<Lumina.Excel.Sheets.ContentFinderCondition>(content, row => row.Name);
        var unsynced = (Svc.Objects.LocalPlayer?.Level ?? 0) >= level + UnsyncedLevelMargin;
        var support = !unsynced && contentType == DungeonContentType
                      && Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.DawnContent>().Any(row => row.Content.RowId == content);
        var mode = !unsynced ? "Support" : contentType switch { TrialContentType => "Trial", RaidContentType => "Raid", _ => "Regular" };
        if (!AutoDutyIpc.IsReady || !AutoDutyIpc.HasPath(territory) || (!unsynced && !support))
        {
            manual.Add(!AutoDutyIpc.IsReady ? Loc.Format(RelicsStrings.RunnerNeedsPlugin, name, "AutoDuty") : Loc.Format(RelicsStrings.ZodiacBookDungeonManual, name));
            return false;
        }

        actions.Add(new(
            Loc.Format(RelicsStrings.RunnerBookDungeon, name),
            () => AutoDutyIpc.TryRun(territory, mode, unsynced, out var error) ? null : error,
            DutyBusy(() => false),
            done,
            AutoDutyIpc.StopOurs));
        return true;
    }

    private static bool LeavingDuty() => Svc.Condition[ConditionFlag.BoundByDuty] || Svc.Condition[ConditionFlag.BetweenAreas];

    // AutoDuty reports stopped before the player is out; job changes and the next duty are refused until then.
    private static Func<bool> DutyBusy(Func<bool> stillWaiting)
    {
        long? stoppedAt = null;
        return () =>
        {
            if (AutoDutyIpc.IsRunningOurs())
            {
                stoppedAt = null;
                return true;
            }

            stoppedAt ??= Environment.TickCount64;
            return (LeavingDuty() || stillWaiting()) && Environment.TickCount64 - stoppedAt < DutyExitMs;
        };
    }

    private StepAction BookFatesAction(List<BookFate> fates, Func<bool> done)
    {
        FateFarm? run = null;
        List<uint> zones = [.. fates.Select(fate => fate.Territory).Distinct()];
        ushort[] only = [.. fates.Select(fate => (ushort)fate.Fate)];
        return new(
            RelicsStrings.RunnerBookFates,
            () =>
            {
                run = new(new GameFateWorld(catalog.Farming!.EscortRule), () => Environment.TickCount64, zones, done, only);
                run.Start();
                return null;
            },
            () =>
            {
                run?.Update();
                return run is { Finished: false };
            },
            done,
            () => run?.Abort(),
            null,
            () => run is { Failure: not FarmFailure.None } failed ? FarmFailureText(failed) : null,
            DrivesItself: true);
    }

    private static StepAction TravelAction(uint territory, Func<bool> skip) => new(
        Loc.Format(RelicsStrings.RunnerTravelTo, ZoneName(territory)),
        () => MappingTheRealmIpc.TryTravelToTerritory(territory, out var error) ? null : error,
        MappingTheRealmIpc.IsTravelling,
        () => skip() || Svc.ClientState.TerritoryType == territory,
        MappingTheRealmIpc.StopOurs,
        null,
        MappingTheRealmIpc.RouteError);

    private uint PoeticsHeld() => TomestonesHeld(PoeticsTomestone);

    private static Lumina.Text.ReadOnly.ReadOnlySeString? ScriptRow(string script, uint row)
    {
        try
        {
            return Svc.Data.GetExcelSheet<ScriptText>(name: script).GetRowOrDefault(row)?.Value;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Could not read {Script}.", script);
            return null;
        }
    }
}
