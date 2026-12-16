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

    private StepAction BooksAction(uint atma, string job)
    {
        bool Complete() => ZodiacProgress.BooksComplete(atma);
        return RunAction(
            RelicsStrings.RunnerZodiacBooks,
            () => new ProgressLoop(() => Environment.TickCount64, Complete, () => BookProgress(atma), () => PlanBookRound(atma, job)),
            Complete,
            LoopOutcome,
            loop => BookStatus(atma, loop));
    }

    private string? BookStatus(uint atma, ProgressLoop loop)
    {
        if (ZodiacProgress.CurrentBook() is not { } book || !catalog.Books.TryGetValue(book.NoteId, out var objectives))
        {
            return null;
        }

        List<string> lines =
        [
            $"{SheetText<Lumina.Excel.Sheets.EventItem>(objectives.EventItem, row => row.Name)}: "
            + Loc.Format(RelicsStrings.ZodiacBookProgress, ZodiacProgress.BooksDone(atma), book.Kills, book.KillsNeeded, book.Dungeons, book.Fates, book.Leves),
            .. BookObjectives(objectives, book).SelectMany(group => group.Items.Select(item => $"    {item.Mark} {item.Text}").Prepend($"{HeadingMark} {group.Header}")),
        ];
        if (loop.CurrentLabel is { } now)
        {
            lines.Add($"→ {now}");
        }

        if (loop.CurrentStatus is { } detail)
        {
            lines.Add(detail);
        }

        return string.Join("\n", lines);
    }

    // A hunt that can't fight, or drops the Atma weapon, would only show after the book's dungeons.
    private bool PlanHuntSettings(List<string> manual)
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

            bool Killed() => ZodiacProgress.CurrentBook() is not { } now || now.KillsBySlot[slot] >= kill.Count;
            var hunted = false;
            actions.Add(TravelAction(kill.Territories[0], Killed));
            // WahTools counts its own kills; a hunt that ends short of the book's count ends the round, not the loop.
            actions.Add(new(
                Loc.Format(RelicsStrings.RunnerBookKill, mob, left),
                () =>
                {
                    hunted = true;
                    return WahToolsIpc.TryHunt(kill.BNpcName, left, out var error) ? null : error;
                },
                WahToolsIpc.IsHunting,
                () => Killed() || (hunted && !WahToolsIpc.IsHunting()),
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

        var allowances = GameLeveBoard.Allowances;
        var journalRoom = GameLeveBoard.JournalRoom;
        for (var index = 0; index < book.Leves.Count; index++)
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

                var bit = index;
                if (MappingTheRealmIpc.IsReady && TextAdvanceIpc.IsEnabled
                    && LeveAction(leve.Leve, () => ZodiacProgress.CurrentBook()?.LeveDone(bit) != false, manual) is { } step)
                {
                    actions.Add(step);
                    allowances -= held ? 0 : 1;
                    journalRoom -= held ? 0 : 1;
                    if (GameLeveBoard.CanDo(leve.Leve) && BossModIpc.IsReady)
                    {
                        continue;
                    }
                }

                manual.Add(Loc.Format(RelicsStrings.ZodiacBookLeve, leveName, ZoneName(leve.Territory)));
            }
        }

        // Normally the book completes by itself; if it stays held, opening it from Key Items makes the game finish it.
        if (!objectivesLeft)
        {
            manual.Add(Loc.Format(RelicsStrings.ZodiacOpenFinishedBook, bookName));
        }

        return (actions, manual);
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

        if (MissingForTalk() is { } missing)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, RelicsStrings.RunnerGetBook, missing));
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

        static bool Held() => ZodiacProgress.CurrentBook() is not null;
        return RunAction(
            RelicsStrings.RunnerGetBook,
            () => new TalkTrade(new GameTradeWorld(GJusana, MorDhona, skipTalk: true), () => Environment.TickCount64, IsMenuEntry, string.Empty, IsBuyQuestion, Held),
            Held,
            run => TalkFailureText(run, string.Empty));
    }

    private const int FillerLevels = 3;

    private StepAction BookFatesAction(List<BookFate> fates, Func<bool> done)
    {
        // Book FATEs that come out of a chain only spawn once other FATEs nearby are done; those are found by level.
        var levels = fates.ToDictionary(fate => fate.Fate, fate => (int)(Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Fate>().GetRowOrDefault(fate.Fate)?.ClassJobLevel ?? 0));
        bool Filler(FateInfo fate) => ZonesLeft().Contains(Svc.ClientState.TerritoryType)
            && fates.Any(wanted => wanted.Territory == Svc.ClientState.TerritoryType && Math.Abs(levels[wanted.Fate] - fate.Level) <= FillerLevels);

        // A FATE done meanwhile takes its zone out of the rotation.
        List<uint> ZonesLeft() => ZodiacProgress.CurrentBook() is { } now && catalog.Books.TryGetValue(now.NoteId, out var book)
            ? [.. book.Fates.Where((fate, index) => !now.FateDone(index) && fates.Contains(fate)).Select(fate => fate.Territory).Distinct()]
            : [];
        ushort[] only = [.. fates.Select(fate => (ushort)fate.Fate)];
        return RunAction(
            RelicsStrings.RunnerBookFates,
            () => new FateFarm(new GameFateWorld(catalog.Farming!.EscortRule), () => Environment.TickCount64, ZonesLeft, done, only, Filler, FateLog),
            done,
            FarmFailureText,
            farm => farm.CurrentFate != 0
                ? $"● {SheetText<Lumina.Excel.Sheets.Fate>(farm.CurrentFate, row => row.Name)} ({ZoneName(farm.CurrentZone)})"
                : $"· {ZoneName(farm.CurrentZone)}: {string.Join(", ", fates.Where(fate => fate.Territory == farm.CurrentZone).Select(fate => SheetText<Lumina.Excel.Sheets.Fate>(fate.Fate, row => row.Name)))}"
                  + (farm.MsUntilNextZone is { } wait ? $" ({TimeSpan.FromMilliseconds(wait):m\\:ss})" : string.Empty));
    }

    private uint PoeticsHeld() => TomestonesHeld(PoeticsTomestone);
}
