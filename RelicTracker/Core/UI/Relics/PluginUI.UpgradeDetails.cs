using Genesis;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private int? armorGroup;
    private bool showOwnedArmorPieces;
    private readonly Dictionary<ArmorSet, string[]> jobArmorGroups = [];

    private void DrawWeaponUpgradeDetail(
        RelicLine weapon, IReadOnlyList<string> jobs, string job, int slot, RelicOwnership ownership)
    {
        int tierCount = VisibleTierCount(weapon);
        if (slot < 0 || tierCount == 0)
        {
            ImGui.TextUnformatted(RelicsStrings.NoUpgradesAvailable);
            return;
        }

        var key = (weapon.CollectType, job, CharacterScope.CurrentContentId);
        if (inspectedRelic != key)
        {
            inspectedRelic = key;
            inspectedTier = null;
        }

        int next = CurrentStepTier(weapon, slot, ownership);
        int selected = Math.Clamp(inspectedTier ?? next, 0, tierCount - 1);
        using var series = ImRaii.PushId(weapon.CollectType);
        var picked = config.DetailJob;
        selected = DrawJobPicker(weapon, jobs, slot, selected, ownership);
        if (config.DetailJob != picked)
        {
            return;
        }

        inspectedTier = selected == Math.Min(next, tierCount - 1) ? null : selected;
        string stepName = weapon.StepName(selected);
        bool stageComplete = ownership.IsStepDoneOrManual(weapon, slot, selected);
        using var pane = ImRaii.Child($"##WeaponUpgrade_{job}_{selected}", new(0, -1), false);
        if (!pane)
        {
            return;
        }

        DrawStageCard(weapon, job, slot, selected, next, tierCount, ownership);
        if (!stageComplete)
        {
            DrawZodiacProgress(weapon, stepName, slot);
            if (weapon.CollectType == "Phantom Weapons")
            {
                DrawPhantomWeaponPlan(weapon, stepName, slot, selected, ownership);
            }
            else
            {
                DrawUpgradePlan(weapon, stepName, slot);
            }
        }

        DrawUpgradeQuestDetails(NoteForDiscipline(catalog.StepNote(weapon.CollectType, QuestDetailsStep(weapon, stepName)), slot));
    }

    private void DrawPhantomWeaponPlan(RelicLine weapon, string stepName, int slot, int tier, RelicOwnership ownership)
    {
        var checklist = ChecklistLines(catalog.StepChecklist(weapon.CollectType, stepName));
        if (stepName == "Occultum")
        {
            DrawRelicChecklist(checklist);
            return;
        }

        var items = GetStepItems(weapon, stepName, slot).ToArray();
        var unlockItems = items.Where(item => item.OneTime).ToArray();
        var upgradeItems = items.Where(item => !item.OneTime).ToArray();
        bool inventoryReady = MogVaultIpc.IsReady;
        if (!inventoryReady && items.Length > 0)
        {
            ImGui.TextWrapped(RelicsStrings.MogVaultIsOffCountsOnlyIncludeItemsOnThisCharacter);
        }

        if (!IsStepUnlockedOnAnyJob(weapon, stepName))
        {
            using var card = Widgets.Card(RelicsStrings.UnlockOnce);
            foreach (var objective in checklist.Where(line => line.StartsWith("Once: ", StringComparison.Ordinal)))
            {
                ImGui.TextWrapped(Sentence(objective[6..]));
            }
            DrawUpgradeItemTasks(unlockItems, inventoryReady);
            if (unlockItems.Any(item => item.Obtain == "craft" && item.Owned < item.Need))
            {
                DrawArtisanCraftButton(weapon, stepName, slot);
            }
        }

        if (stepName == "Umbrae" && IsQuestAccepted(PhantomProgress.AetherQuest) && PhantomProgress.Aether() is { } aether)
        {
            using var card = Widgets.Card(RelicsStrings.ZodiacProgressHeader);
            ImGui.TextWrapped(Loc.Format(RelicsStrings.PhantomAether, aether[0], PhantomProgress.FullAether, aether[1], aether[2], aether[3]));
        }

        if (upgradeItems.Length > 0)
        {
            using var card = Widgets.Card(RelicsStrings.GetMaterials);
            DrawUpgradeItemTasks(upgradeItems, inventoryReady);
        }

        using var turnIn = Widgets.Card(RelicsStrings.TurnIn);
        var arcanite = upgradeItems.FirstOrDefault(item => GameSheets.English<Lumina.Excel.Sheets.Item>().GetRowOrDefault(item.ItemId)?.Name.ToString()
                           .Contains("Arcanite", StringComparison.OrdinalIgnoreCase) == true).Name
                       ?? RelicsStrings.Arcanite;
        if (tier == 0)
        {
            ImGui.TextWrapped(Loc.Format(RelicsStrings.BringItemToDodokkuli, arcanite));
        }
        else
        {
            ImGui.TextWrapped(Loc.Format(RelicsStrings.BringItemAndWeaponToDodokkuli, arcanite, GameText.Name(weapon.StepName(tier - 1))));
            if (!ownership.IsStepDoneOrManual(weapon, slot, tier - 1))
            {
                ImGui.TextColored(MutedColor, RelicsStrings.ThePreviousUpgradeIsStillIncomplete);
            }
        }
    }

    private void DrawUpgradePlan(RelicLine weapon, string stepName, int slot)
    {
        var items = GetStepItems(weapon, stepName, slot).ToArray();
        bool zodiacStart = weapon.CollectType == "A Relic Reborn" && stepName == "Relic";
        string[] checklist = zodiacStart
            ? ZodiacQuestChecklist(items).ToArray()
            : ChecklistLines(NoteForDiscipline(catalog.StepChecklist(weapon.CollectType, stepName), slot));
        bool inventoryReady = MogVaultIpc.IsReady;
        if (!inventoryReady && items.Length > 0)
        {
            ImGui.TextWrapped(RelicsStrings.MogVaultIsOffCountsOnlyIncludeItemsOnThisCharacter);
        }

        var unlockItems = items.Where(item => item.OneTime).ToArray();
        bool showUnlock = !IsStepUnlockedOnAnyJob(weapon, stepName)
            && (unlockItems.Length > 0 || checklist.Any(line => line.StartsWith("Once: ", StringComparison.Ordinal)));
        bool unlockHasCrafts = showUnlock && unlockItems.Any(item => item.Obtain == "craft");
        if (showUnlock)
        {
            using var card = Widgets.Card(RelicsStrings.UnlockOnce);
            foreach (var objective in checklist.Where(line => line.StartsWith("Once: ", StringComparison.Ordinal)))
            {
                ImGui.TextWrapped(Sentence(objective[6..]));
            }
            DrawUpgradeItemTasks(unlockItems, inventoryReady);
            if (unlockHasCrafts)
            {
                DrawArtisanCraftButton(weapon, stepName, slot);
            }
        }

        // Translated checklists keep the English lines 1:1, so the English text decides which line is which.
        string[] english = zodiacStart
            ? checklist
            : ChecklistLines(NoteForDiscipline(catalog.StepChecklist(weapon.CollectType, stepName, english: true), slot));
        if (english.Length != checklist.Length)
        {
            english = checklist;
        }

        var objectiveLines = Enumerable.Range(0, checklist.Length)
            .Where(index => !english[index].StartsWith("Once: ", StringComparison.Ordinal))
            .ToArray();
        var objectives = objectiveLines
            .Select(index => english[index].StartsWith("Per weapon: ", StringComparison.Ordinal) ? Sentence(WithoutLabel(checklist[index])) : checklist[index])
            .ToArray();
        var lastObjective = objectiveLines.Length > 0 ? english[objectiveLines[^1]] : string.Empty;
        bool endsWithTurnIn = objectives.Length > 1
            && (lastObjective.StartsWith("Return to ", StringComparison.Ordinal)
                || lastObjective.StartsWith("Bring ", StringComparison.Ordinal)
                || lastObjective.StartsWith("Hand ", StringComparison.Ordinal)
                || lastObjective.StartsWith("Deliver ", StringComparison.Ordinal)
                || lastObjective.StartsWith("Turn ", StringComparison.Ordinal)
                || lastObjective.StartsWith("Trade ", StringComparison.Ordinal));
        DrawLucisSalvagerHint(weapon, slot);

        if (data.Expansions.TryGetValue(weapon.Expansion, out var sheet))
        {
            var rewardIndex = ShoppingListBuilder.BuildQuestRewardIndex(sheet);
            DrawStepQuestRewards($"{weapon.CollectType}|{stepName}|Rewards",
                ShoppingListBuilder.GetQuestRewards(stepName, rewardIndex, CreateOwnedLookup(),
                    ExpansionNames.IsTools(weapon.Expansion) ? slot : -1));
        }

        var upgradeItems = items.Where(item => !item.OneTime).ToArray();
        bool craftBesideItem = zodiacStart && upgradeItems.Any(item => item.Obtain == "craft");
        if (upgradeItems.Length > 0)
        {
            using var card = Widgets.Card(RelicsStrings.GetMaterials);
            DrawUpgradeItemTasks(upgradeItems, inventoryReady,
                craftBesideItem ? () => DrawArtisanCraftButton(weapon, stepName, slot) : null);
            if (!unlockHasCrafts && !craftBesideItem)
            {
                DrawArtisanCraftButton(weapon, stepName, slot);
            }
        }
        else if (!unlockHasCrafts)
        {
            DrawArtisanCraftButton(weapon, stepName, slot);
        }

        DrawRelicChecklist(endsWithTurnIn ? objectives[..^1] : objectives, endsWithTurnIn ? objectives[^1] : null);
    }

    private void DrawZodiacProgress(RelicLine weapon, string stepName, int slot)
    {
        if (weapon.CollectType == "Anima Weapons")
        {
            DrawAnimaProgress(weapon, stepName, slot);
            return;
        }

        if (weapon.CollectType != "A Relic Reborn")
        {
            return;
        }

        uint From(string step) => weapon.RelicId(slot, weapon.Steps.IndexOf(step));
        string? text = stepName switch
        {
            "Animus" => Loc.Format(ZodiacProgress.CurrentBook() is null ? RelicsStrings.ZodiacBooksDone : RelicsStrings.ZodiacBooksFinished, BooksFinished(From("Atma"))),
            "Nexus" => ZodiacProgress.Light(From("Novus")) is { } light
                ? Loc.Format(RelicsStrings.ZodiacLight, light, ZodiacProgress.FullLight)
                : RelicsStrings.ZodiacNovusNotSoulglazed,
            "Zeta" => ZodiacProgress.Mahatma(From("Zodiac")) is { } mahatma
                ? mahatma.Complete ? RelicsStrings.ZodiacMahatmaComplete
                : Loc.Format(RelicsStrings.ZodiacMahatma, mahatma.Mahatma, ZodiacProgress.MahatmaCount, mahatma.Resonance, ZodiacProgress.ResonancePerMahatma)
                : null,
            _ => null,
        };
        if (text is null)
        {
            return;
        }

        using var card = Widgets.Card(RelicsStrings.ZodiacProgressHeader);
        ImGui.TextWrapped(text);
        if (stepName == "Animus" && ZodiacProgress.CurrentBook() is { } current && catalog.Books.TryGetValue(current.NoteId, out var objectives))
        {
            DrawBookObjectives(objectives, current);
        }
    }

    private void DrawAnimaProgress(RelicLine weapon, string stepName, int slot)
    {
        var tier = weapon.Steps.IndexOf(stepName);
        if (tier <= 0 || GetOnCharacterItemCount(weapon.RelicId(slot, tier - 1)) == 0)
        {
            return;
        }

        string? text = stepName switch
        {
            "Complete" => catalog.QuestsFor(weapon.CollectType, stepName) is { Repeatable: [var upgrade, ..] }
                          && IsQuestAccepted(upgrade + 65536u) && AnimaProgress.Density() is { } density
                ? Loc.Format(RelicsStrings.AnimaDensity, Math.Min(density, AnimaProgress.FullDensity), AnimaProgress.FullDensity)
                : null,
            "Reconditioned" => AnimaProgress.Growth() is { } growth
                ? Loc.Format(RelicsStrings.AnimaGrowth, growth.Allocated, AnimaProgress.GrowthCap, growth.Treated)
                : null,
            _ => null,
        };
        if (text is null)
        {
            return;
        }

        using var card = Widgets.Card(RelicsStrings.ZodiacProgressHeader);
        ImGui.TextWrapped(text);
    }

    private static void DrawBookObjectives(ZodiacBook book, ZodiacProgress.Book progress)
    {
        DrawWrapped(MutedColor, $"{RelicsStrings.ZodiacBookObjectives}: {SheetText<Lumina.Excel.Sheets.EventItem>(book.EventItem, row => row.Name)}");
        ImGui.Spacing();
        var groups = BookObjectives(book, progress);
        Widgets.Columns(230f,
            () => DrawBookGroups(groups.Where((_, index) => index != BookKillsGroup)),
            () => DrawBookGroups([groups[BookKillsGroup]]));
    }

    private static void DrawBookGroups(IEnumerable<(string Header, List<(char Mark, string Text)> Items)> groups)
    {
        foreach (var (header, items) in groups)
        {
            var fraction = (float)items.Count(item => item.Mark == Done) / Math.Max(1, items.Count);
            ImGui.TextUnformatted(header);
            Widgets.Bar(fraction, Widgets.Available, fraction >= 1f ? GoodColor : ProgressColor);
            foreach (var (mark, text) in items)
            {
                DrawMarked(mark, text);
            }

            ImGui.Spacing();
        }
    }

    private static void DrawMarked(char mark, string text)
    {
        ImGui.TextColored(MarkColor(mark), mark.ToString());
        ImGui.SameLine(0f, ImGui.GetFontSize() * 0.3f);
        DrawWrapped(MarkColor(mark), text);
    }

    private const int BookKillsGroup = 2;
    private const char Done = '✓';
    private const char Started = '●';
    private const char NotStarted = '·';
    // The game font has no ▸; » is plain Latin-1.
    private const char HeadingMark = StatusSplit.Heading;

    private static System.Numerics.Vector4 MarkColor(char mark) => mark switch { Done => GoodColor, Started => Theme.Colors.Text, _ => MutedColor };

    // Started = some kills counted, or the leve already in the journal.
    private static List<(string Header, List<(char Mark, string Text)> Items)> BookObjectives(ZodiacBook book, ZodiacProgress.Book progress)
    {
        static char Mark(bool done, bool started) => done ? Done : started ? Started : NotStarted;
        static (string, List<(char, string)>) Group(string name, List<(char Mark, string Text)> items) =>
            ($"{name} {items.Count(item => item.Mark == Done)}/{items.Count}", items);

        List<(char, string)> dungeons = [.. book.Dungeons.Select((dungeon, index) =>
            (Mark(progress.DungeonDone(index), false), DutyName(dungeon.Content)))];
        List<(char, string)> fates = [.. book.Fates.Select((fate, index) =>
            (Mark(progress.FateDone(index), false), $"{SheetText<Lumina.Excel.Sheets.Fate>(fate.Fate, row => row.Name)} ({ZoneName(fate.Territory)})"))];
        List<(char, string)> kills = [.. book.Kills.Select((kill, index) =>
            (Mark(progress.KillsBySlot[index] >= kill.Count, progress.KillsBySlot[index] > 0),
                $"{SheetText<Lumina.Excel.Sheets.BNpcName>(kill.BNpcName, row => row.Singular)} {Math.Min(progress.KillsBySlot[index], kill.Count)}/{kill.Count} ({ZoneName(kill.Territories[0])})"))];
        List<(char, string)> leves = [.. book.Leves.Select((leve, index) =>
            (Mark(progress.LeveDone(index), GameLeveBoard.Held(leve.Leve)), $"{SheetText<Lumina.Excel.Sheets.Leve>(leve.Leve, row => row.Name)} ({ZoneName(leve.Territory)})"))];
        return [Group(RelicsStrings.BookDungeons, dungeons), Group(RelicsStrings.BookFates, fates), Group(RelicsStrings.BookKills, kills), Group(RelicsStrings.BookLeves, leves)];
    }

    private static string SheetText<T>(uint row, Func<T, Lumina.Text.ReadOnly.ReadOnlySeString> text) where T : struct, Lumina.Excel.IExcelRow<T> =>
        Svc.Data.GetExcelSheet<T>().GetRowOrDefault(row) is { } value ? text(value).ExtractText() : row.ToString();

    private static string ZoneName(uint territory) =>
        SheetText<Lumina.Excel.Sheets.TerritoryType>(territory, row => row.PlaceName.Value.Name);

    private static void DrawUpgradeItemTasks(IReadOnlyList<StepItem> items, bool inventoryReady, Action? drawCraft = null)
    {
        foreach (var item in items)
        {
            uint remaining = item.Need > item.Owned ? item.Need - item.Owned : 0;
            bool ready = item.Resolved && inventoryReady && remaining == 0;
            string state = !item.Resolved ? Loc.Format(RelicsStrings.CountNeeded, item.Need)
                : ready ? RelicsStrings.Ready : remaining == 0 ? RelicsStrings.InBags : Loc.Format(RelicsStrings.CountLeft, remaining);
            using var id = ImRaii.PushId(item.Name);
            using var indent = ImRaii.PushIndent(ImGui.GetFontSize() * item.Depth, false, item.Depth > 0);
            string source = item.IsCraftProduct ? RelicsStrings.TurnInSource : item.IsPrecraft ? RelicsStrings.Precraft : item.IsScrip ? RelicsStrings.Scrips : item.Where ?? string.Empty;
            var counts = item.Resolved
                ? Loc.Format(RelicsStrings.NeedHave, item.Need, item.OwnedInventory)
                : Loc.Format(RelicsStrings.NeedInventoryCountUnavailable, item.Need);
            var credit = item.OwnedQuestCredit > 0 ? Loc.Format(RelicsStrings.CoveredByQuestRewards, item.OwnedQuestCredit) : null;
            var details = string.Join(" · ", new[] { counts, source, credit }.Where(part => !string.IsNullOrEmpty(part)));

            var icon = ImGui.GetFrameHeight() * 1.3f;
            var start = ImGui.GetCursorPos();
            var chipLeft = start.X + Widgets.Available - Widgets.ChipWidth(state);
            DrawSeriesIcon(item.ItemId, icon);
            ImGui.SetCursorPos(start with { X = chipLeft });
            Widgets.Chip(state, ready ? GoodColor : ShortColor);
            ImGui.SetCursorPos(start with { X = start.X + icon + ImGui.GetStyle().ItemSpacing.X });
            ImGui.BeginGroup();
            ImGui.PushTextWrapPos(chipLeft - ImGui.GetStyle().ItemSpacing.X);
            ImGui.TextUnformatted(item.Name);
            DrawWrapped(MutedColor, details);
            ImGui.PopTextWrapPos();
            if (item.Obtain == "craft" && drawCraft is not null)
            {
                drawCraft();
                drawCraft = null;
            }

            ImGui.EndGroup();
            ImGui.SetCursorPos(start with { Y = Math.Max(ImGui.GetCursorPosY(), start.Y + icon + ImGui.GetStyle().ItemSpacing.Y) });
            ImGui.Dummy(System.Numerics.Vector2.Zero);
        }
    }

    private void DrawArmorUpgradeDetail(ArmorLine armor, RelicOwnership ownership)
    {
        var sets = armor.Sets.Where(set => set.Tiers.Count > 0).ToArray();
        if (sets.Length == 0)
        {
            ImGui.TextUnformatted(RelicsStrings.NoArmorSetsAvailable);
            return;
        }

        var key = (armor, CharacterScope.CurrentContentId);
        if (armorSelection != key)
        {
            armorSelection = key;
            showOwnedArmorPieces = false;
            armorSetIndex = Math.Max(0, Array.FindIndex(sets, set =>
                FirstIncompleteArmorTier(set, ownership, DefaultArmorGroup(set)) < set.Tiers.Count));
            armorGroup = DefaultArmorGroup(sets[armorSetIndex]);
            inspectedArmorTier = null;
            if (pendingArmorFocus is { } focus
                && Array.FindIndex(sets, candidate => candidate.Name == focus.Set) is var focusSet and >= 0)
            {
                armorSetIndex = focusSet;
                armorGroup = focus.Piece / ArmorCostCalculator.PiecesPerSet;
                inspectedArmorTier = focus.Tier;
            }

            pendingArmorFocus = null;
        }

        ImGui.SetNextItemWidth(Math.Min(190, ImGui.GetContentRegionAvail().X));
        using (var picker = ImRaii.Combo("##ArmorSet", GameText.Name(sets[armorSetIndex].Name)))
        {
            if (picker)
            {
                for (int index = 0; index < sets.Length; index++)
                {
                    if (ImGui.Selectable(GameText.Name(sets[index].Name) + "##" + index, armorSetIndex == index))
                    {
                        bool changedGroupType = IsJobArmorSet(sets[index]) != IsJobArmorSet(sets[armorSetIndex]);
                        armorSetIndex = index;
                        if (changedGroupType)
                        {
                            armorGroup = DefaultArmorGroup(sets[index]);
                        }
                        inspectedArmorTier = null;
                    }
                }
            }
        }

        var set = sets[armorSetIndex];
        var groups = ArmorGroups(set);
        ImGui.SameLine();
        ImGui.Checkbox(RelicsStrings.ShowOwned + "##show_owned", ref showOwnedArmorPieces);

        using var setScope = ImRaii.PushId(set.Name);
        int selected = DrawArmorGroupTierTable(set, groups,
            inspectedArmorTier ?? Math.Min(FirstIncompleteArmorTier(set, ownership, armorGroup), set.Tiers.Count - 1), ownership);
        inspectedArmorTier = selected == Math.Min(FirstIncompleteArmorTier(set, ownership, armorGroup), set.Tiers.Count - 1) ? null : selected;
        var tier = set.Tiers[selected];
        using var pane = ImRaii.Child($"##ArmorUpgrade_{tier.CollectType}_{armorGroup}", new(0, -1), false);
        if (!pane)
        {
            return;
        }

        DrawRelicChecklist(ChecklistLines(catalog.StepChecklist(armor.LineName, tier.CollectType)));
        if (ArmorAutoTracked)
        {
            DrawArmorPieceTasks(armor, set, tier, ownership, groups);
        }
        else
        {
            ImGui.TextWrapped(RelicsStrings.EnableMogVaultOrLinkFfxivCollectInSetupToSeeWhichPiecesYouOwn);
        }
        DrawUpgradeQuestDetails(catalog.StepNote(armor.LineName, string.Empty));
    }

    private void DrawArmorPieceTasks(
        ArmorLine armor, ArmorSet set, ArmorTier tier, RelicOwnership ownership, IReadOnlyList<string> groups)
    {
        var (start, count) = ArmorGroupRange(tier, armorGroup);
        string heading = showOwnedArmorPieces ? RelicsStrings.Pieces : RelicsStrings.MissingPieces;
        ImGui.TextColored(HeaderColor, heading);
        var exchangeTier = set.Name == ArmorCostCalculator.PhantomVisionSet && tier.Label is "+1" or "+2"
            ? armor.Sets.FirstOrDefault(candidate => candidate.Name == ArmorCostCalculator.ArcanautsSet)?
                .Tiers.FirstOrDefault(candidate => candidate.Label == tier.Label)
            : null;

        bool drewPiece = false;
        int previousRole = -1;
        for (int index = start; index < start + count; index++)
        {
            bool owned = ownership.IsArmorPieceOwned(tier.CollectType, index);
            if (owned && !showOwnedArmorPieces)
            {
                continue;
            }

            int role = index / ArmorCostCalculator.PiecesPerSet;
            if (armorGroup is null && role != previousRole)
            {
                if (previousRole >= 0)
                {
                    ImGui.Spacing();
                    ImGui.Separator();
                }

                ImGui.TextColored(ProgressColor, role < groups.Count ? GameText.Job(groups[role]) : Loc.Format(RelicsStrings.SetNumber, role + 1));
                previousRole = role;
            }

            drewPiece = true;
            uint itemId = index < tier.PieceIds.Count ? tier.PieceIds[index] : 0;
            string name = ItemDisplayNames.Resolve(itemId, $"Piece {index % ArmorCostCalculator.PiecesPerSet + 1}");
            string cost = ArmorPieceCostLabel(armor, tier, index);
            using var id = ImRaii.PushId(index);
            using var detail = DrawMaterialTask(itemId, name, owned ? RelicsStrings.Owned : RelicsStrings.Missing, owned ? string.Empty : cost, owned);
            if (!detail || owned || exchangeTier is null || index >= exchangeTier.PieceIds.Count)
            {
                continue;
            }

            uint exchangeId = exchangeTier.PieceIds[index];
            if (exchangeId != 0)
            {
                string exchange = ItemDisplayNames.Resolve(exchangeId, RelicsStrings.TheMatchingArcanautsPiece);
                ImGui.TextWrapped(Loc.Format(RelicsStrings.OrExchangeItemAtTheNorthHornArmorer, exchange));
            }
        }

        if (!drewPiece)
        {
            ImGui.TextUnformatted(RelicsStrings.EveryPieceInThisSelectionIsOwned);
        }
    }

    private static (int Start, int Count) ArmorGroupRange(ArmorTier tier, int? role)
    {
        if (role is not { } index)
        {
            return (0, tier.Pieces);
        }

        int start = index * ArmorCostCalculator.PiecesPerSet;
        return (start, Math.Clamp(tier.Pieces - start, 0, ArmorCostCalculator.PiecesPerSet));
    }

    private static (int Owned, int Total) ArmorGroupProgress(ArmorTier tier, RelicOwnership ownership, int? role)
    {
        var (start, count) = ArmorGroupRange(tier, role);
        int owned = role is null ? ownership.OwnedPieceCount(tier.CollectType, tier.Pieces)
            : Enumerable.Range(start, count).Count(index => ownership.IsArmorPieceOwned(tier.CollectType, index));
        return (owned, count);
    }

    private static int FirstIncompleteArmorTier(ArmorSet set, RelicOwnership ownership, int? role)
    {
        int index = set.Tiers.FindIndex(tier =>
        {
            var (owned, total) = ArmorGroupProgress(tier, ownership, role);
            return owned < total;
        });
        return index < 0 ? set.Tiers.Count : index;
    }

    private static bool IsJobArmorSet(ArmorSet set) => set.Name == "Eurekan";

    private static int? DefaultArmorGroup(ArmorSet set)
    {
        string? job = EnglishJobs.Current;
        int index = set.Tiers[0].PieceIds.Chunk(ArmorCostCalculator.PiecesPerSet).ToList()
            .FindIndex(pieces => EnglishJobs.ForItem(pieces[0]).Contains(job));
        return index >= 0 ? index : null;
    }

    private string[] ArmorGroups(ArmorSet set)
    {
        if (!IsJobArmorSet(set))
        {
            return ArmorRoleLabels;
        }
        if (!jobArmorGroups.TryGetValue(set, out var groups))
        {
            groups = set.Tiers[0].PieceIds.Chunk(ArmorCostCalculator.PiecesPerSet)
                .Select((pieces, index) => EnglishJobs.ForItem(pieces[0]).FirstOrDefault() ?? $"Job set {index + 1}")
                .ToArray();
            jobArmorGroups[set] = groups;
        }
        return groups;
    }

    // One row per job, one column per stage; clicking a cell opens that job's stage.
    private int DrawJobStageTable(RelicLine line, IReadOnlyList<string> jobs, int slot, int selected, RelicOwnership ownership)
    {
        var tiers = VisibleTierCount(line);
        var rowHeight = ImGui.GetFrameHeight();
        var height = Math.Min((jobs.Count + 1) * (rowHeight + ImGui.GetStyle().CellPadding.Y * 2) + 8f, ImGui.GetContentRegionAvail().Y * 0.4f);
        using var table = ImRaii.Table("##JobStageTable", tiers + 1,
            ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollX | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingFixedFit,
            new(0, height));
        if (!table)
        {
            return selected;
        }

        ImGui.TableSetupScrollFreeze(1, 1);
        ImGui.TableSetupColumn(RelicsStrings.Job, ImGuiTableColumnFlags.WidthFixed, ImGui.GetFontSize() * 3.5f);
        for (var tier = 0; tier < tiers; tier++)
        {
            var name = GameText.Name(line.StepName(tier));
            ImGui.TableSetupColumn(name, ImGuiTableColumnFlags.WidthFixed, Math.Min(ImGui.CalcTextSize(name).X, ImGui.GetFontSize() * 7f) + 4f);
        }

        ImGui.TableHeadersRow();
        for (var row = 0; row < jobs.Count; row++)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var next = CurrentStepTier(line, row, ownership);
            using (ImRaii.PushColor(ImGuiCol.Text, row == slot ? HeaderColor : MutedColor))
            {
                if (ImGui.Selectable(GameText.Job(jobs[row]) + "##job", row == slot, ImGuiSelectableFlags.None, new(0, rowHeight)))
                {
                    SelectJob(line, jobs[row]);
                    selected = Math.Min(next, tiers - 1);
                }
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(Loc.Format(RelicsStrings.JobOpensCurrentStage, GameText.Job(jobs[row])));
            }

            for (var tier = 0; tier < tiers; tier++)
            {
                ImGui.TableNextColumn();
                using var id = ImRaii.PushId(row * 100 + tier);
                var done = ownership.IsStepDoneOrManual(line, row, tier);
                var mark = done ? "✓" : tier == next ? "●" : "·";
                using (ImRaii.PushColor(ImGuiCol.Text, done ? GoodColor : tier == next ? WarningColor : MutedColor))
                {
                    if (ImGui.Selectable(mark, row == slot && tier == selected, ImGuiSelectableFlags.None, new(0, rowHeight)))
                    {
                        SelectJob(line, jobs[row]);
                        inspectedTier = tier == next ? null : tier;
                        selected = tier;
                    }
                }

                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip($"{GameText.Job(jobs[row])} - {GameText.Name(line.StepName(tier))}\n{ItemDisplayNames.Resolve(line.RelicId(row, tier))}");
                }
            }
        }

        return selected;
    }

    // One row per job or role (plus "all"), one column per tier; clicking a cell opens that group's tier.
    private int DrawArmorGroupTierTable(ArmorSet set, string[] groups, int selected, RelicOwnership ownership)
    {
        var rowHeight = ImGui.GetFrameHeight();
        var height = Math.Min((groups.Length + 2) * (rowHeight + ImGui.GetStyle().CellPadding.Y * 2) + 8f, ImGui.GetContentRegionAvail().Y * 0.4f);
        using var table = ImRaii.Table("##ArmorGroupTierTable", set.Tiers.Count + 1,
            ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollX | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingFixedFit,
            new(0, height));
        if (!table)
        {
            return selected;
        }

        ImGui.TableSetupScrollFreeze(1, 1);
        ImGui.TableSetupColumn(RelicsStrings.Job, ImGuiTableColumnFlags.WidthFixed, ImGui.GetFontSize() * 6f);
        foreach (var tier in set.Tiers)
        {
            ImGui.TableSetupColumn(GameText.Name(tier.Label), ImGuiTableColumnFlags.WidthFixed, ImGui.GetFontSize() * 3.5f);
        }

        ImGui.TableHeadersRow();
        for (var row = -1; row < groups.Length; row++)
        {
            int? group = row < 0 ? null : row;
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var label = group is { } index ? GameText.Job(groups[index]) : IsJobArmorSet(set) ? RelicsStrings.AllJobs : RelicsStrings.AllRoles;
            ImGui.TextColored(group == armorGroup ? HeaderColor : MutedColor, label);
            var next = FirstIncompleteArmorTier(set, ownership, group);
            for (var tierIndex = 0; tierIndex < set.Tiers.Count; tierIndex++)
            {
                ImGui.TableNextColumn();
                using var id = ImRaii.PushId((row + 1) * 100 + tierIndex);
                var (owned, total) = ArmorGroupProgress(set.Tiers[tierIndex], ownership, group);
                var done = total > 0 && owned >= total;
                using (ImRaii.PushColor(ImGuiCol.Text, done ? GoodColor : tierIndex == next ? WarningColor : MutedColor))
                {
                    if (ImGui.Selectable($"{owned}/{total}", group == armorGroup && tierIndex == selected, ImGuiSelectableFlags.None, new(0, rowHeight)))
                    {
                        armorGroup = group;
                        selected = tierIndex;
                    }
                }

                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip($"{label} - {GameText.Name(set.Tiers[tierIndex].Label)}");
                }
            }
        }

        return selected;
    }

    private void DrawUpgradeQuestDetails(string? note)
    {
        if (!string.IsNullOrWhiteSpace(note) && ImGui.CollapsingHeader(RelicsStrings.QuestDetails + "##quest_details"))
        {
            DrawNote(note);
        }
    }
}
