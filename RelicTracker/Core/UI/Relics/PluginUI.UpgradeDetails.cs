using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private int? armorGroup;
    private bool showOwnedArmorPieces;
    private readonly Dictionary<ArmorSet, string[]> jobArmorGroups = [];

    private readonly record struct UpgradeTier(string Name, uint ItemId, string Status, bool Complete);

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
        var tiers = Enumerable.Range(0, tierCount).Select(index =>
        {
            bool complete = ownership.IsStepDoneOrManual(weapon, slot, index);
            return new UpgradeTier(weapon.StepName(index), weapon.RelicId(slot, index),
                complete ? RelicsStrings.Complete : index == next ? RelicsStrings.NextUpgrade : RelicsStrings.LaterUpgrade, complete);
        }).ToArray();

        using var series = ImRaii.PushId(weapon.CollectType);
        selected = DrawUpgradeTierRow(tiers, selected);
        inspectedTier = selected == Math.Min(next, tierCount - 1) ? null : selected;
        string stepName = tiers[selected].Name;
        using var pane = ImRaii.Child($"##WeaponUpgrade_{job}_{selected}", new(0, -1), false);
        if (!pane)
        {
            return;
        }

        ImGui.TextColored(HeaderColor, Loc.Format(RelicsStrings.StepAndJob, GameText.Name(stepName), GameText.Job(job)));
        if (tiers[selected].Complete)
        {
            ImGui.TextColored(GoodColor, RelicsStrings.UpgradeComplete);
        }
        else
        {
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
        DrawAllJobsGrid(weapon, jobs, job, ownership);
    }

    private void DrawPhantomWeaponPlan(RelicLine weapon, string stepName, int slot, int tier, RelicOwnership ownership)
    {
        DrawStepRunner(weapon, stepName, slot);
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
            ImGui.Spacing();
            ImGui.TextColored(HeaderColor, RelicsStrings.UnlockOnce);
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

        ImGui.Spacing();
        ImGui.TextColored(HeaderColor, RelicsStrings.GetMaterials);
        if (inventoryReady && upgradeItems.Length > 0 && upgradeItems.All(item => item.Resolved && item.Owned >= item.Need))
        {
            ImGui.SameLine();
            ImGui.TextColored(GoodColor, RelicsStrings.MaterialsReady);
        }
        DrawUpgradeItemTasks(upgradeItems, inventoryReady);

        ImGui.Spacing();
        ImGui.TextColored(HeaderColor, RelicsStrings.TurnIn);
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
            ImGui.TextColored(HeaderColor, RelicsStrings.UnlockOnce);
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
        DrawRelicChecklist(endsWithTurnIn ? objectives[..^1] : objectives);
        DrawLucisSalvagerHint(weapon, slot);
        DrawZodiacProgress(weapon, stepName, slot);
        DrawStepRunner(weapon, stepName, slot);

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
            ImGui.TextColored(HeaderColor, RelicsStrings.GetMaterials);
            if (inventoryReady && upgradeItems.Any(item => item.Depth == 0)
                && upgradeItems.All(item => item.Depth > 0 || (item.Resolved && item.Owned >= item.Need)))
            {
                ImGui.SameLine();
                ImGui.TextColored(GoodColor, RelicsStrings.MaterialsReady);
            }
            DrawUpgradeItemTasks(upgradeItems, inventoryReady,
                craftBesideItem ? () => DrawArtisanCraftButton(weapon, stepName, slot) : null);
        }
        if (!unlockHasCrafts && !craftBesideItem)
        {
            DrawArtisanCraftButton(weapon, stepName, slot);
        }
        if (endsWithTurnIn)
        {
            ImGui.Spacing();
            ImGui.TextColored(HeaderColor, RelicsStrings.TurnIn);
            ImGui.TextWrapped(objectives[^1]);
        }
    }

    private static void DrawZodiacProgress(RelicLine weapon, string stepName, int slot)
    {
        if (weapon.CollectType != "A Relic Reborn")
        {
            return;
        }

        uint From(string step) => weapon.RelicId(slot, weapon.Steps.IndexOf(step));
        string? text = stepName switch
        {
            "Animus" => ZodiacProgress.CurrentBook() is { } book
                ? Loc.Format(RelicsStrings.ZodiacBookProgress, ZodiacProgress.BooksDone(From("Atma")), book.Kills, book.KillsNeeded, book.Dungeons, book.Fates, book.Leves)
                : Loc.Format(RelicsStrings.ZodiacBooksDone, ZodiacProgress.BooksDone(From("Atma"))),
            "Nexus" => ZodiacProgress.Light(From("Novus")) is { } light
                ? Loc.Format(RelicsStrings.ZodiacLight, light, ZodiacProgress.FullLight)
                : RelicsStrings.ZodiacNovusNotSoulglazed,
            "Zodiac" => RelicsStrings.ZodiacRecreationManual,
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

        ImGui.TextColored(HeaderColor, RelicsStrings.ZodiacProgressHeader);
        ImGui.TextWrapped(text);
        ImGui.Spacing();
    }

    private static void DrawUpgradeItemTasks(IReadOnlyList<StepItem> items, bool inventoryReady, Action? drawCraft = null)
    {
        foreach (var item in items)
        {
            uint remaining = item.Need > item.Owned ? item.Need - item.Owned : 0;
            bool ready = item.Resolved && inventoryReady && remaining == 0;
            string state = !item.Resolved ? Loc.Format(RelicsStrings.CountNeeded, item.Need)
                : ready ? RelicsStrings.Ready : remaining == 0 ? RelicsStrings.InBags : Loc.Format(RelicsStrings.CountLeft, remaining);
            float indent = ImGui.GetFontSize() * item.Depth;
            if (indent > 0)
            {
                ImGui.Indent(indent);
            }
            using var id = ImRaii.PushId(item.Name);
            string source = item.IsCraftProduct ? RelicsStrings.TurnInSource : item.IsPrecraft ? RelicsStrings.Precraft : item.IsScrip ? RelicsStrings.Scrips : item.Where ?? string.Empty;
            using (var detail = DrawMaterialTask(item.ItemId, item.Name, state, source, ready))
            {
                if (detail)
                {
                    ImGui.TextWrapped(item.Resolved
                        ? Loc.Format(RelicsStrings.NeedHave, item.Need, item.OwnedInventory)
                        : Loc.Format(RelicsStrings.NeedInventoryCountUnavailable, item.Need));
                    if (item.OwnedQuestCredit > 0)
                    {
                        ImGui.TextUnformatted(Loc.Format(RelicsStrings.CoveredByQuestRewards, item.OwnedQuestCredit));
                    }
                }
            }
            if (item.Obtain == "craft" && drawCraft is not null)
            {
                drawCraft();
                drawCraft = null;
            }
            if (indent > 0)
            {
                ImGui.Unindent(indent);
            }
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
        string allGroups = IsJobArmorSet(set) ? RelicsStrings.AllJobs : RelicsStrings.AllRoles;
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Math.Min(150, ImGui.GetContentRegionAvail().X));
        using (var picker = ImRaii.Combo("##ArmorGroup",
                   armorGroup is int group ? GameText.Job(groups[group]) : allGroups))
        {
            if (picker)
            {
                if (ImGui.Selectable(allGroups, armorGroup is null))
                {
                    armorGroup = null;
                    inspectedArmorTier = null;
                }
                for (int index = 0; index < groups.Length; index++)
                {
                    if (ImGui.Selectable($"{GameText.Job(groups[index])}##{index}", armorGroup == index))
                    {
                        armorGroup = index;
                        inspectedArmorTier = null;
                    }
                }
            }
        }
        ImGui.SameLine();
        ImGui.Checkbox(RelicsStrings.ShowOwned + "##show_owned", ref showOwnedArmorPieces);

        int next = FirstIncompleteArmorTier(set, ownership, armorGroup);
        int automatic = Math.Min(next, set.Tiers.Count - 1);
        var tiers = set.Tiers.Select((tier, index) =>
        {
            var (owned, total) = ArmorGroupProgress(tier, ownership, armorGroup);
            var (start, count) = ArmorGroupRange(tier, armorGroup);
            uint icon = tier.PieceIds.Skip(start).Take(count).FirstOrDefault(id => id != 0);
            bool complete = total > 0 && owned >= total;
            return new UpgradeTier(tier.Label, icon,
                index == next ? Loc.Format(RelicsStrings.OwnedTotalNext, owned, total) : Loc.Format(RelicsStrings.OwnedTotalPieces, owned, total), complete);
        }).ToArray();

        using var setScope = ImRaii.PushId(set.Name);
        int selected = DrawUpgradeTierRow(tiers, inspectedArmorTier ?? automatic);
        inspectedArmorTier = selected == automatic ? null : selected;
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
        if (role is not int index)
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

    private static int DrawUpgradeTierRow(IReadOnlyList<UpgradeTier> tiers, int selected)
    {
        ImGui.Spacing();
        float cellWidth = tiers.Max(tier => ImGui.CalcTextSize(GameText.Name(tier.Name)).X)
            + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X + 2 * ImGui.GetStyle().CellPadding.X;
        cellWidth = Math.Max(cellWidth, ImGui.GetFontSize() * 8);
        int columns = Math.Clamp((int)(ImGui.GetContentRegionAvail().X / cellWidth), 1, tiers.Count);
        using var table = ImRaii.Table("##UpgradeTierRow", columns, ImGuiTableFlags.SizingStretchSame);
        if (!table)
        {
            return selected;
        }

        ImGui.TableNextRow();
        for (int index = 0; index < tiers.Count; index++)
        {
            ImGui.TableNextColumn();
            using var id = ImRaii.PushId(index);
            var tier = tiers[index];
            DrawSeriesIcon(tier.ItemId, ImGui.GetFrameHeight());
            ImGui.SameLine();
            if (ImGui.Selectable(GameText.Name(tier.Name), index == selected))
            {
                selected = index;
            }
            ImGui.TextColored(tier.Complete ? GoodColor : MutedColor, tier.Status);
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
