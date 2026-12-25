using Dalamud.Game.ClientState.Conditions;
using ECommons.ExcelServices;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Fates;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const uint GJusana = 1006976;
    private const uint MorDhona = 156;
    private const uint PoeticsPerBook = 100;
    private const uint CurtanaAtma = 7824;
    private const string BookScript = "custom/001/CmnDefRelicWeapon025GetNote_00167";
    // GetNote's menu rows: categories 3-6 (PLD sword 9-12), PLD "swords" 7, the purchase yes/no 24.
    private static readonly uint[] CategoryRows = [3, 4, 5, 6];
    private static readonly uint[] SwordCategoryRows = [9, 10, 11, 12];
    private const uint SwordRow = 7;
    private static readonly uint[] ShieldCategoryRows = [13, 14];
    private const uint ShieldRow = 8;
    private const uint BuyQuestionRow = 24;
    private const uint HolyShieldAtma = 7833;
    private const uint HolyShieldAnimus = 7843;

    private static uint[] AtmasOf(uint atma) => atma == CurtanaAtma ? [atma, HolyShieldAtma] : [atma];

    private static bool AllBooksComplete(uint atma) => AtmasOf(atma).All(ZodiacProgress.BooksComplete);

    private static (int Done, int Total) BookCount(uint atma) =>
        (AtmasOf(atma).Sum(ZodiacProgress.BooksDone), AtmasOf(atma).Sum(weapon => ZodiacProgress.Groups(weapon)?.Sum() ?? 0));

    private StepAction BooksAction(uint atma, Job job)
    {
        bool Complete() => AllBooksComplete(atma);
        return RunAction(
            RelicsStrings.RunnerZodiacBooks,
            () =>
            {
                var checks = new BookFateChecks();
                var finished = BookCount(atma).Done;
                return new ProgressLoop(() => Environment.TickCount64, Complete, () => BookProgress(atma), () =>
                {
                    if (BookCount(atma).Done is var books && books > finished)
                    {
                        finished = books;
                        JunkCleanup.Tidy();
                    }

                    return PlanBookRound(atma, job, checks);
                });
            },
            Complete,
            LoopOutcome,
            loop => BookStatus(atma, loop));
    }

    private static string BooksFinished(uint atma) => BookCount(atma) is var (done, total) ? $"{done}/{total}" : string.Empty;

    private string? BookStatus(uint atma, ProgressLoop loop)
    {
        if (ZodiacProgress.CurrentBook() is not { } book || !catalog.Books.TryGetValue(book.NoteId, out var objectives))
        {
            return null;
        }

        List<string> lines =
        [
            $"{SheetText<Lumina.Excel.Sheets.EventItem>(objectives.EventItem, row => row.Name)} · {Loc.Format(RelicsStrings.ZodiacBooksFinished, BooksFinished(atma))}",
            .. BookObjectives(objectives, book).SelectMany(group => group.Items.Select(item => $"    {item.Mark} {item.Text}").Prepend($"{HeadingMark} {group.Header}")),
        ];
        if (loop.CurrentLabel is { } now)
        {
            lines.Add($"{StatusSplit.Arrow} {now}");
        }

        if (loop.CurrentStatus is { } detail)
        {
            lines.Add(detail);
        }

        return string.Join("\n", lines);
    }

    private bool PlanHuntSettings(List<ManualStep> manual)
    {
        var huntsLeft = ZodiacProgress.CurrentBook() is not { } book || !catalog.Books.TryGetValue(book.NoteId, out var targets)
            || targets.Kills.Where((kill, index) => book.KillsBySlot[index] < kill.Count).Any();
        if (!huntsLeft || !WahToolsIpc.IsReady || WahToolsIpc.Hunter() is not { } hunter)
        {
            return true;
        }

        var ready = true;
        var (name, plugin) = hunter.UsesBossMod ? ("Boss Mod", "BossMod") : ("Wrath Combo", "WrathCombo");
        if (!IpcGate.IsLoaded(plugin))
        {
            manual.Add(Loc.Format(RelicsStrings.HuntFighterOff, name));
            ready = false;
        }

        if (hunter.SwapsGearset)
        {
            manual.Add(RelicsStrings.HuntSwapsGearset);
            ready = false;
        }

        if (hunter.LeavesAfterwards)
        {
            manual.Add(RelicsStrings.HuntLeavesAfterwards);
        }

        return ready;
    }

    private int BookProgress(uint atma)
    {
        var progress = BookCount(atma).Done * 100;
        // A finished book is already counted in BooksDone, so it counts as no book held until it is traded in.
        var book = ZodiacProgress.CurrentBook() is { } held && !(catalog.Books.TryGetValue(held.NoteId, out var data) && ZodiacProgress.Finished(held, data)) ? held : (ZodiacProgress.Book?)null;
        if (book is { } open)
        {
            progress += 1 + open.Kills + System.Numerics.BitOperations.PopCount(open.Objectives);
        }

        return (progress * 1_000) + (book is null ? (int)Math.Min(PoeticsHeld(), PoeticsPerBook) : 0);
    }

    private (List<StepAction> Actions, List<ManualStep> Manual) PlanBookRound(uint atma, Job job, BookFateChecks checks)
    {
        List<StepAction> actions = [];
        List<ManualStep> manual = [];
        if (ZodiacProgress.CurrentBook() is null && PoeticsHeld() < PoeticsPerBook && PlanTomestoneRun(PoeticsTomestone, actions))
        {
            return (actions, manual);
        }

        if (!PlanJobAndWeapon(job, atma, actions, manual))
        {
            return (actions, manual);
        }

        if (atma == CurtanaAtma)
        {
            actions.Add(EquipOffHandAction(HolyShieldAtma));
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

        if (AtmasOf(atma).All(weapon => ZodiacProgress.RelicRow(weapon) != current.RelicId))
        {
            manual.Add(Loc.Format(RelicsStrings.ZodiacBookOtherWeapon, SheetText<Lumina.Excel.Sheets.EventItem>(book.EventItem, row => row.Name)));
            return (actions, manual);
        }

        // A started leve counts as a duty, which refuses the FATE checks and travel the round begins with.
        var started = Svc.Condition[ConditionFlag.BoundByDuty]
            ? book.Leves.FindIndex(leve => GameLeveBoard.Started(leve.Leve) && GameLeveBoard.CanDo(leve.Leve))
            : -1;
        if (started >= 0 && !current.LeveDone(started) && MappingTheRealmIpc.IsReady && BossModIpc.IsReady
            && LeveAction(book.Leves[started].Leve, () => ZodiacProgress.CurrentBook()?.LeveDone(started) != false, manual) is { } resume)
        {
            actions.Add(resume);
            return (actions, manual);
        }

        var bookName = SheetText<Lumina.Excel.Sheets.EventItem>(book.EventItem, row => row.Name);
        var objectivesLeft = false;
        List<BookFate> fates = [.. book.Fates.Where((_, index) => !current.FateDone(index))];
        bool FatesDone() => ZodiacProgress.CurrentBook() is not { } now || book.Fates.Select((_, index) => index).All(now.FateDone);
        var fatesRun = fates.Count > 0 && BossModIpc.IsReady && MappingTheRealmIpc.IsReady;
        var fateZones = BookFateZones(fates);
        var otherWork = false;
        void AddFateCheck()
        {
            if (fatesRun)
            {
                actions.Add(BookFatesAction(fates, FatesDone, checks));
            }
        }

        HashSet<uint> runBefore = [];
        HashSet<uint> unpaid = [];
        for (var index = 0; index < book.Dungeons.Count; index++)
        {
            if (current.DungeonDone(index))
            {
                continue;
            }

            objectivesLeft = true;
            var bit = index;
            var dungeon = book.Dungeons[index];
            List<StepAction> duty = [];
            if (!PlanDuty(dungeon.Content, dungeon.Territory, dungeon.Level, DungeonContentType, () => ZodiacProgress.CurrentBook()?.DungeonDone(bit) != false, duty, manual))
            {
                continue;
            }

            PlanZodiacQuest(dungeon.Content, runBefore, actions, unpaid);
            runBefore.Add(dungeon.Content);
            AddFateCheck();
            if (fatesRun)
            {
                // shortcut: the zone is picked when the round is planned and can be done by then, fix it once travel between FATE zones is no longer skipped.
                actions.Add(TravelAction(checks.Next(fateZones, Svc.ClientState.TerritoryType),
                    () => FatesDone() || BookFateZones(fates).Contains(Svc.ClientState.TerritoryType)));
            }

            actions.AddRange(duty);
            otherWork = true;
        }

        var huntsReady = PlanHuntSettings(manual);
        var kills = book.Kills.Select((kill, slot) => (Kill: kill, Slot: slot, Zone: kill.Territories.FirstOrDefault(fateZones.Contains, kill.Territories[0])))
            .Where(hunt => hunt.Kill.Count > current.KillsBySlot[hunt.Slot])
            .OrderBy(hunt => !fateZones.Contains(hunt.Zone));
        foreach (var (kill, slot, zone) in kills)
        {
            objectivesLeft = true;
            if (!huntsReady)
            {
                continue;
            }

            if (!WahToolsIpc.IsReady || !MappingTheRealmIpc.IsReady)
            {
                var mob = SheetText<Lumina.Excel.Sheets.BNpcName>(kill.BNpcName, row => row.Singular);
                manual.Add(NeedsPlugin(Loc.Format(RelicsStrings.RunnerBookKill, mob, kill.Count - current.KillsBySlot[slot]), !WahToolsIpc.IsReady ? "WahTools" : "MappingTheRealm"));
                continue;
            }

            if (!fateZones.Contains(zone))
            {
                AddFateCheck();
            }

            AddRepair(actions);
            actions.Add(TravelAction(zone, () => ZodiacProgress.CurrentBook() is not { } now || now.KillsBySlot[slot] >= kill.Count));
            actions.Add(BookHuntAction(kill, zone, slot, fatesRun ? fates : [], FatesDone, checks));
            otherWork = true;
        }

        if (fates.Count > 0)
        {
            objectivesLeft = true;
        }

        var allowances = GameLeveBoard.Allowances;
        var journalRoom = GameLeveBoard.JournalRoom;
        HashSet<uint> leveUnlocks = [];
        foreach (var index in Enumerable.Range(0, book.Leves.Count).OrderByDescending(index => GameLeveBoard.CanDo(book.Leves[index].Leve)))
        {
            if (!current.LeveDone(index))
            {
                objectivesLeft = true;
                var leve = book.Leves[index];
                var leveName = SheetText<Lumina.Excel.Sheets.Leve>(leve.Leve, row => row.Name);
                var held = GameLeveBoard.Held(leve.Leve);
                if (!held && allowances <= 0)
                {
                    manual.Add(Loc.Format(RelicsStrings.LeveNoAllowance, leveName));
                    continue;
                }

                if (!held && journalRoom <= 0)
                {
                    manual.Add(Loc.Format(RelicsStrings.LeveJournalFull, leveName));
                    continue;
                }

                if (!held && LockedLeveQuest(leve.Leve) is { } locked)
                {
                    if (!QuestionableIpc.IsReady || !QuestionableIpc.HasPath(locked) || !(IsQuestAccepted(locked + 65536u) || QuestionableIpc.CanStart(locked)))
                    {
                        var task = Loc.Format(RelicsStrings.RunnerDoQuest, QuestName(locked));
                        ManualStep unlock = QuestionableIpc.IsReady ? task : NeedsPlugin(task, "Questionable");
                        if (!manual.Contains(unlock))
                        {
                            manual.Add(unlock);
                        }

                        continue;
                    }

                    if (leveUnlocks.Add(locked))
                    {
                        actions.Add(QuestAction(locked, RelicsStrings.RunnerDoQuest, () => IsQuestDone(locked + 65536u)));
                    }
                }

                var bit = index;
                if (MappingTheRealmIpc.IsReady
                    && LeveAction(leve.Leve, () => ZodiacProgress.CurrentBook()?.LeveDone(bit) != false, manual) is { } step)
                {
                    AddFateCheck();
                    AddRepair(actions);
                    actions.Add(step);
                    allowances -= held ? 0 : 1;
                    journalRoom -= held ? 0 : 1;
                    if (GameLeveBoard.CanDo(leve.Leve) && BossModIpc.IsReady)
                    {
                        otherWork = true;
                        continue;
                    }
                }

                manual.Add(Loc.Format(RelicsStrings.ZodiacBookLeve, leveName, ZoneName(leve.Territory)));
            }
        }

        if (fatesRun)
        {
            actions.Add(otherWork ? BookFatesAction(fates, FatesDone, checks) : BookFatesAction(fates, FatesDone));
        }
        else
        {
            foreach (var fate in fates)
            {
                manual.Add(NeedsPlugin($"{SheetText<Lumina.Excel.Sheets.Fate>(fate.Fate, row => row.Name)} ({ZoneName(fate.Territory)})",
                    !BossModIpc.IsReady ? "Boss Mod" : "MappingTheRealm"));
            }
        }

        if (!objectivesLeft && !(PoeticsHeld() < PoeticsPerBook && PlanTomestoneRun(PoeticsTomestone, actions))
            && BuyBookAction(atma, manual, current.NoteId) is { } next)
        {
            actions.Add(next);
        }

        return (actions, manual);
    }

    private StepAction? BuyBookAction(uint atma, List<ManualStep> manual, uint finishedNote = 0)
    {
        var paladin = atma == CurtanaAtma;
        var (weapon, category) = ZodiacOverlap.NextBook(
            [.. AtmasOf(atma).Select(relic => (ZodiacProgress.Groups(relic) ?? [], Enumerable.Range(0, 4).Select(index => ZodiacProgress.BooksInCategory(relic, index)).ToArray()))],
            DoesZodiacQuests);
        if (category < 0)
        {
            return null;
        }

        if (MissingForTalk() is { } missing)
        {
            manual.Add(NeedsPlugin(RelicsStrings.RunnerGetBook, missing));
            return null;
        }

        if (PoeticsHeld() < PoeticsPerBook)
        {
            manual.Add(RelicsStrings.ZodiacNeedPoetics);
            return null;
        }

        var exchange = SheetText<Lumina.Excel.Sheets.CustomTalk>(BookTalk, row => row.MainOption);
        var categoryText = ScriptRow(BookScript, (!paladin ? CategoryRows : weapon == 0 ? SwordCategoryRows : ShieldCategoryRows)[category]);
        var kindText = paladin ? ScriptRow(BookScript, weapon == 0 ? SwordRow : ShieldRow) : null;
        var question = ScriptRow(BookScript, BuyQuestionRow);
        if (exchange.Length == 0 || categoryText is null || question is null || (paladin && kindText is null))
        {
            manual.Add(RelicsStrings.RunnerGetBook);
            return null;
        }

        bool IsMenuEntry(string entry) =>
            string.Equals(entry, exchange, StringComparison.OrdinalIgnoreCase)
            || TextMatches(categoryText.Value, entry)
            || (kindText is { } kind && TextMatches(kind, entry));

        // Only while no book or the finished one is held: the other yes/no here discards the held book.
        bool IsBuyQuestion(string shown) => (ZodiacProgress.CurrentBook() is not { } held || held.NoteId == finishedNote) && TextMatches(question.Value, shown);

        bool Held() => ZodiacProgress.CurrentBook() is { } held && held.NoteId != finishedNote;
        return RunAction(
            RelicsStrings.RunnerGetBook,
            () => new TalkTrade(new GameTradeWorld(GJusana, MorDhona), MappingTheRealmIpc.TripClock, IsMenuEntry, string.Empty, IsBuyQuestion, Held, menuHandler: BookTalk),
            Held,
            run => TalkFailureText(run, string.Empty));
    }

    private const uint BookTalk = 721063;

    // The first FATE brings up the second; the Fate sheet doesn't say so (consolegameswiki).
    private static readonly Dictionary<ushort, ushort> FateChains = new()
    {
        [568] = 569, // Gauging / Breaching North Tidegate
        [570] = 571, // Gauging / Breaching South Tidegate
        [610] = 611, // The Enemy / Enmity of My Enemy
    };

    private static ushort[] LeadIns(IReadOnlyCollection<ushort> wanted) => [.. FateChains.Where(chain => wanted.Contains(chain.Value)).Select(chain => chain.Key)];

    private StepAction BookFatesAction(List<BookFate> fates, Func<bool> done, BookFateChecks? checks = null)
    {
        ushort[] listed = [.. fates.Select(fate => (ushort)fate.Fate)];
        var leadIns = LeadIns(listed);
        ushort[] only = [.. listed, .. leadIns];
        var world = new GameFateWorld(catalog.Farming!.EscortRule, Gear);
        if (checks is not null)
        {
            return checks.CheckAction(
                RelicsStrings.RunnerBookFates,
                () => Environment.TickCount64,
                () => BookFateZones(fates),
                () => Svc.ClientState.TerritoryType,
                done,
                zone => new FateFarm(world, MappingTheRealmIpc.TripClock, () => BookFateZones(fates).Contains(zone) ? [zone] : [],
                    () => done() || !BookFateZones(fates).Contains(zone), only, RunnerLog, BookFateChecks.LookMs, leadIns),
                FarmFailureText,
                farm => BookFateStatus(fates, farm, RelicsStrings.FarmWaitingMovingOn));
        }

        FateFarm Stay() => new(world, MappingTheRealmIpc.TripClock, () => BookFateZones(fates), done, only, RunnerLog, leadIns: leadIns);
        if (config.HopWorldsForFates && MappingTheRealmIpc.CanVisitWorlds)
        {
            return RunAction(
                RelicsStrings.RunnerBookFates,
                () => new FateWorldTour(new GameWorldTravel(), () => Environment.TickCount64, GameWorldTravel.OtherWorlds(), () => BookFateZones(fates), done,
                    (zone, home) => new FateFarm(world, MappingTheRealmIpc.TripClock, () => BookFateZones(fates).Contains(zone) ? [zone] : [],
                        () => done() || !BookFateZones(fates).Contains(zone), only, RunnerLog, home ? FateFarm.BookQuietMs : BookFateChecks.LookMs, leadIns),
                    Stay, RunnerLog),
                done,
                tour => tour.Error ?? (tour.FailedFarm is { } farm ? FarmFailureText(farm) : null),
                tour => tour.Visiting != 0 ? Loc.Format(RelicsStrings.RunnerTravelTo, WorldName(tour.Visiting))
                    : tour.Farm is { } farm ? BookFateStatus(fates, farm, tour.WorldComesNext ? RelicsStrings.FarmWaitingNextWorld : null) : null);
        }

        return RunAction(
            RelicsStrings.RunnerBookFates,
            Stay,
            done,
            FarmFailureText,
            farm => BookFateStatus(fates, farm));
    }

    private string BookFateStatus(List<BookFate> fates, FateFarm farm, string? waiting = null) => farm.CurrentFate != 0
        ? FarmNow(farm)
        : $"{FarmNow(farm, waiting)}\n· {ZoneName(farm.CurrentZone)}: {string.Join(", ", fates.Where(fate => fate.Territory == farm.CurrentZone).Select(fate => SheetText<Lumina.Excel.Sheets.Fate>(fate.Fate, row => row.Name)))}";

    private List<BookFate> OpenBookFates(List<BookFate> fates) => ZodiacProgress.CurrentBook() is { } now && catalog.Books.TryGetValue(now.NoteId, out var book)
        ? [.. book.Fates.Where((fate, index) => !now.FateDone(index) && fates.Contains(fate))]
        : [];

    private static ushort[] WithLeadIns(List<BookFate> fates)
    {
        ushort[] listed = [.. fates.Select(fate => (ushort)fate.Fate)];
        return [.. listed, .. LeadIns(listed)];
    }

    private List<uint> BookFateZones(List<BookFate> fates) => [.. OpenBookFates(fates).Select(fate => fate.Territory).Distinct()];

    private StepAction BookHuntAction(BookKill kill, uint zone, int slot, List<BookFate> fates, Func<bool> fatesDone, BookFateChecks checks)
    {
        var mob = SheetText<Lumina.Excel.Sheets.BNpcName>(kill.BNpcName, row => row.Singular);
        bool Killed() => ZodiacProgress.CurrentBook() is not { } now || now.KillsBySlot[slot] >= kill.Count;
        int Left() => ZodiacProgress.CurrentBook() is { } now ? kill.Count - now.KillsBySlot[slot] : 0;
        var world = new GameFateWorld(catalog.Farming!.EscortRule, Gear);
        FateBreakHunt? hunt = null;
        var action = RunAction(
            Loc.Format(RelicsStrings.RunnerBookKill, mob, Left()),
            () => hunt = new FateBreakHunt(
                () => Environment.TickCount64,
                () => WahToolsIpc.TryBookHunt(kill.BNpcName, Left(), out var error) ? null : error,
                WahToolsIpc.IsHunting,
                WahToolsIpc.StopOurHunt,
                Killed,
                () => fates.Count > 0 && !fatesDone() ? FateFarm.Up(world, WithLeadIns(OpenBookFates(fates))) : (ushort)0,
                fate => FateChains.TryGetValue(fate, out var second)
                    ? new FateFarm(world, MappingTheRealmIpc.TripClock, () => [Svc.ClientState.TerritoryType], fatesDone, [fate, second], RunnerLog, 0, [fate])
                    : new FateFarm(world, MappingTheRealmIpc.TripClock, () => [Svc.ClientState.TerritoryType], fatesDone, [fate], RunnerLog, 0)),
            // WahTools counts its own kills; a hunt that ends short of the book's count ends the round, not the loop.
            () => Killed() || hunt?.Succeeded == true,
            run => run.Error ?? (run.FailedFarm is { } farm ? FarmFailureText(farm) : null),
            run => run.Farm is { } farm ? BookFateStatus(fates, farm, RelicsStrings.FarmWaitingMovingOn) : null);
        return !BookFateZones(fates).Contains(zone) ? action : action with
        {
            Finished = () =>
            {
                if (hunt is not null)
                {
                    checks.Checked(Environment.TickCount64, zone);
                }
            },
        };
    }

    private uint PoeticsHeld() => TomestonesHeld(PoeticsTomestone);
}
