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
    private const uint LeveMenuNothing = 8;

    private StepAction BooksAction(uint atma, string job)
    {
        bool complete() => ZodiacProgress.BooksComplete(atma);
        return RunAction(
            RelicsStrings.RunnerZodiacBooks,
            () => new ProgressLoop(() => Environment.TickCount64, complete, () => BookProgress(atma), () => PlanBookRound(atma, job)),
            complete,
            LoopOutcome);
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

        var allowances = GameLeveBoard.Allowances;
        var journalRoom = GameLeveBoard.JournalRoom;
        for (var index = 0; index < book.Leves.Count; index++)
        {
            if (!current.LeveDone(index))
            {
                objectivesLeft = true;
                var leve = book.Leves[index];
                var leveName = SheetText<Lumina.Excel.Sheets.Leve>(leve.Leve, row => row.Name);
                if (!GameLeveBoard.Held(leve.Leve))
                {
                    if (allowances <= 0)
                    {
                        manual.Add(Loc.Format(RelicsStrings.LeveNoAllowance, leveName));
                        continue;
                    }

                    if (journalRoom <= 0)
                    {
                        manual.Add(Loc.Format(RelicsStrings.LeveJournalFull, leveName));
                        continue;
                    }

                    if (MappingTheRealmIpc.IsReady && TextAdvanceIpc.IsEnabled && AcceptLeveAction(leve.Leve) is { } accept)
                    {
                        actions.Add(accept);
                        allowances--;
                        journalRoom--;
                    }
                }

                manual.Add(Loc.Format(RelicsStrings.ZodiacBookLeve, leveName, ZoneName(leve.Territory)));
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

        static bool held() => ZodiacProgress.CurrentBook() is not null;
        return RunAction(
            RelicsStrings.RunnerGetBook,
            () => new TalkTrade(new GameTradeWorld(GJusana, MorDhona, skipTalk: true), () => Environment.TickCount64, IsMenuEntry, string.Empty, IsBuyQuestion, held),
            held,
            run => TalkFailureText(run, string.Empty));
    }

    // The levemete's menu (leve/GuildLeveAssignment): Battlecraft row 1, the three companies 9-11, "Nothing." row 8.
    private StepAction? AcceptLeveAction(uint leveId)
    {
        var leve = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Leve>().GetRowOrDefault(leveId);
        var levemete = leve?.LevelLevemete.ValueNullable;
        var menu = Svc.Data.GetExcelSheet<ECommons.ExcelServices.Sheets.QuestDialogueText>(name: "leve/GuildLeveAssignment");
        uint category = leve?.LeveAssignmentType.RowId switch { 1 => 1, 13 => 9, 14 => 10, 15 => 11, _ => 0 };
        var categoryText = menu.GetRowOrDefault(category)?.Value;
        var nothingText = menu.GetRowOrDefault(LeveMenuNothing)?.Value;
        if (leve is null || levemete is null || category == 0 || categoryText is null || nothingText is null)
        {
            return null;
        }

        var name = leve.Value.Name.ExtractText();
        bool held() => GameLeveBoard.Held(leveId);
        bool IsMenuEntry(string entry) => TextMatches(held() ? nothingText.Value : categoryText.Value, entry);
        return RunAction(
            Loc.Format(RelicsStrings.RunnerAcceptLeve, name),
            () => new TalkTrade(new GameTradeWorld(levemete.Value.Object.RowId, levemete.Value.Territory.RowId, skipTalk: true), () => Environment.TickCount64,
                IsMenuEntry, string.Empty, null, () => held() && GameLeveBoard.Closed, window: () => GameLeveBoard.Step(leveId, name) ? null : name),
            held,
            run => run.Failure == TradeFailure.NoShopRow && run.Detail == name ? Loc.Format(RelicsStrings.LeveNotOffered, name) : TalkFailureText(run, string.Empty));
    }

    private StepAction BookFatesAction(List<BookFate> fates, Func<bool> done)
    {
        List<uint> zones = [.. fates.Select(fate => fate.Territory).Distinct()];
        ushort[] only = [.. fates.Select(fate => (ushort)fate.Fate)];
        return RunAction(
            RelicsStrings.RunnerBookFates,
            () => new FateFarm(new GameFateWorld(catalog.Farming!.EscortRule), () => Environment.TickCount64, () => zones, done, only),
            done,
            FarmFailureText);
    }

    private uint PoeticsHeld() => TomestonesHeld(PoeticsTomestone);
}
