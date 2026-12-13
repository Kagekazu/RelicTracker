using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private int? inspectedTier;
    private (string Series, string Job, ulong Character) inspectedRelic;

    private void DrawRelicTab()
    {
        if (DrawCatalogLoadError())
        {
            return;
        }

        RefreshCollectIfStale();

        var expansion = config.DetailExpansionId;
        var armor = catalog.ArmorLinesFor(expansion).FirstOrDefault(line => line.LineName == config.DetailCollectType);
        var weapon = catalog.LinesFor(expansion).FirstOrDefault(line => line.CollectType == config.DetailCollectType);
        if (armor is null && weapon is null)
        {
            DrawWelcome();
            return;
        }

        ImGui.TextColored(HeaderColor, armor is not null || weapon is not null ? GameText.Name(armor?.LineName ?? weapon?.CollectType) : RelicsStrings.UpgradePath);
        ImGui.SameLine();
        ImGui.TextColored(MutedColor, GameText.Expansion(expansion));

        var ownership = GetOwnership();

        if (armor is not null)
        {
            DrawRelicArmorStatusChips(armor, ownership);
            EndStickyHeader();
            DrawArmorUpgradeDetail(armor, ownership);
            return;
        }

        if (weapon is null)
        {
            ImGui.TextColored(MutedColor, RelicsStrings.NoRelicLinesAvailable);
            EndStickyHeader();
            return;
        }

        var jobList = weapon.JobList;
        var job = jobList.Contains(config.DetailJob, StringComparer.Ordinal)
            ? config.DetailJob
            : jobList.ElementAtOrDefault(DefaultJobSlot(weapon, ownership)) ?? string.Empty;

        DrawFinishRelicButton(weapon, job, IndexOfJob(jobList, job), ownership, DrawRelicWeaponStatusChips());
        EndStickyHeader();

        var slotIndex = IndexOfJob(jobList, job);
        DrawWeaponUpgradeDetail(weapon, jobList, job, slotIndex, ownership);
    }

    private bool DrawRelicWeaponStatusChips()
    {
        ImGui.Spacing();
        var chip = false;
        if (!MogVaultIpc.IsReady && !CollectActive)
        {
            DrawStatusChip(RelicsStrings.SavedProgress, StatusChipKind.Muted);
            chip = true;
        }
        else if (CollectActive && ffxivCollect.IsLoading)
        {
            DrawStatusChip(RelicsStrings.Syncing, StatusChipKind.Warn);
            chip = true;
        }

        return chip;
    }

    private static string QuestDetailsStep(RelicLine line, string stepName) =>
        line.CollectType == "Eureka Weapons"
            ? stepName switch
            {
                "Base +1" or "Base +2" => "Base",
                "Pagos +1" => "Pagos",
                "Elemental +2" => "Elemental +1",
                "Hydatos +1" or "Base (Physeos)" => "Hydatos",
                _ => stepName,
            }
            : stepName;

    private static int IndexOfJob(IReadOnlyList<string> jobList, string job)
    {
        for (var i = 0; i < jobList.Count; i++)
        {
            if (string.Equals(jobList[i], job, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static string LucisCategoryLabel(string category) =>
        category == "crafter" ? RelicsStrings.CrafterLower : RelicsStrings.GathererLower;

    private static IEnumerable<string> ZodiacQuestChecklist(IReadOnlyList<StepItem> items)
    {
        var weapon = items.FirstOrDefault(item => item.Obtain == "craft");
        var materia = items.FirstOrDefault(item => item.ObtainVia == "Market Board");
        var oil = items.FirstOrDefault(item => item.ObtainVia == "Tomestones");

        yield return RelicsStrings.FollowGeroltsRelicRebornQuestForThisJob;
        if (weapon.Name is not null && materia.Name is not null)
        {
            yield return Loc.Format(RelicsStrings.TurnInWeaponMeldedWithMateria, weapon.Name, materia.Need, materia.Name);
        }
        if (oil.Name is not null)
        {
            yield return Loc.Format(RelicsStrings.BuyOilForPoeticsFromAurianaThenHandItToGerolt, oil.Name);
        }
    }

    private static string[] ChecklistLines(string? checklist) =>
        checklist?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    private static void DrawRelicChecklist(IEnumerable<string> checklist)
    {
        using var lines = checklist.GetEnumerator();
        if (!lines.MoveNext())
        {
            return;
        }

        ImGui.TextColored(HeaderColor, RelicsStrings.WhatToDo);
        do
        {
            ImGui.Bullet();
            ImGui.SameLine();
            ImGui.TextWrapped(lines.Current);
        }
        while (lines.MoveNext());

        ImGui.Spacing();
    }

    private void DrawArtisanCraftButton(RelicLine line, string stepName, int slotIndex)
    {
        if (StageRunnable(line, stepName, slotIndex) && CurrentStepTier(line, slotIndex, GetOwnership()) == line.Steps.IndexOf(stepName))
        {
            return;
        }

        // Tool lines: one list per crafter class. Weapon lines: the job's own list if the step has
        // one (the Zodiac base weapons), else one list per step across all classes; a one-time
        // step's list goes away once any job is past that step.
        var isTools = ExpansionNames.IsTools(line.Expansion);
        if ((isTools && slotIndex > 7)
            || (!isTools && StepCraftsAreOneTime(line, stepName) && IsStepUnlockedOnAnyJob(line, stepName)))
        {
            return;
        }

        var artisanStep = isTools ? ArtisanIpc.ArtisanStepFor(stepName, slotIndex, GetOnCharacterItemCount) : stepName;
        var craftSlot = isTools || ArtisanIpc.IsPerJobStep(stepName) ? slotIndex : ArtisanIpc.AllClassesSlot;
        if (!ArtisanIpc.TryGetRelicToolListId(artisanStep, craftSlot, out _))
        {
            return;
        }

        var resplendentTier = artisanStep.StartsWith("Resplendent ", StringComparison.Ordinal) ? artisanStep[^1..] : null;
        using (ImRaii.Disabled(stepRunner.IsRunning || ArtisanIpc.IsBusy()))
        {
            var label = resplendentTier is null ? RelicsStrings.CraftWithArtisan : Loc.Format(RelicsStrings.CraftComponentWithArtisan, resplendentTier);
            if (ImGui.Button(label + "##craft_artisan"))
            {
                chainLine = null;
                stepRunnerTitle = $"{GameText.Name(stepName)}: {label}";
                StartRun($"materials|{stepName}|{slotIndex}",
                    [WithCraftPrep(ArtisanListAction(label, artisanStep, craftSlot), () => CraftTargets(line, stepName, slotIndex), CraftJob(line, slotIndex))], []);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(resplendentTier is not null
            ? Loc.Format(RelicsStrings.ArtisanResplendentTooltip, resplendentTier)
            : isTools
                ? RelicsStrings.ArtisanToolTooltip
                : ArtisanIpc.IsPerJobStep(stepName)
                    ? RelicsStrings.ArtisanPerJobTooltip
                    : RelicsStrings.ArtisanStepTooltip);
        }
    }

    // The Phantom gate crafts: every crafted material of the step is a one-time item.
    private bool StepCraftsAreOneTime(RelicLine line, string stepName) =>
        data.Expansions.TryGetValue(line.Expansion, out var sheet)
        && sheet.Materials
            .Where(row => row.Obtain == "craft" && string.Equals(row.Step?.Trim(), stepName, StringComparison.OrdinalIgnoreCase))
            .All(row => row.OneTime);

    private IEnumerable<StepItem> GetStepItems(RelicLine line, string stepName, int slotIndex)
    {
        if (!data.Expansions.TryGetValue(line.Expansion, out var sheet))
        {
            return [];
        }

        var isTools = ExpansionNames.IsTools(line.Expansion);
        var oneTimeUnlocked = IsStepUnlockedOnAnyJob(line, stepName);
        Func<uint, uint> ownedLookup = ShoppingListBuilder.HqAware(sheet, CreateOwnedLookup());
        var questIndex = ShoppingListBuilder.BuildQuestRewardIndex(sheet);
        return StepMaterials.Build(sheet, stepName, isTools, slotIndex, row => row.OneTime && (oneTimeUnlocked || IsQuestDone(row.UnlockQuest)), Count)
            .Select(item => new StepItem(
                ItemDisplayNames.Label(item.Row.MaterialIds, item.Name) + (item.Row.Hq ? ShoppingListBuilder.HqMark : string.Empty),
                data.MaterialSources.TryGetValue(item.Name, out var source) ? DataText.Get("material_sources", source, item.Name) : item.Row.ObtainLabel,
                item.Count.Need,
                item.Count.Inventory,
                item.Count.Credit,
                item.Row.MaterialIds.Count > 0,
                item.Depth,
                item.IsCraftProduct,
                item.IsPrecraft,
                item.IsScrip,
                item.Row.Obtain,
                item.Row.ObtainVia,
                item.Row.MaterialIds.FirstOrDefault(id => id != 0),
                item.Row.OneTime,
                item.Row.UnlockQuest,
                item.Row.Hq,
                item.Row.MaterialIds));

        MaterialCount Count(ExpansionMaterialRow row, uint need)
        {
            var ids = row.MaterialIds;
            // Collectables traded for components: only ones good enough count, and components already held cover some.
            if (ExchangeSourceFor(line, stepName, slotIndex, ids) is var (component, source))
            {
                need = (uint)((component.Need + source.PerCollectable - 1) / source.PerCollectable);
                return new(need, Math.Min(need, CollectableCount(source.Collectable, source.MinCollectability)), GetOnCharacterItemCount(component.Item) / (uint)source.PerCollectable);
            }

            if (ItemExchangeFor(line, stepName, slotIndex, ids) is { } trade)
            {
                need = (uint)((trade.Need + trade.ReceiveCount - 1) / trade.ReceiveCount * trade.CostCount);
                return new(need, ShoppingListBuilder.OwnedTowardNeed(ids, need, ownedLookup),
                    Math.Min(need, GetOnCharacterItemCount(trade.Item) / (uint)trade.ReceiveCount * (uint)trade.CostCount));
            }

            return new(need, ShoppingListBuilder.OwnedTowardNeed(ids, need, ownedLookup),
                ShoppingListBuilder.QuestCreditFor(stepName, row.Material!.Trim(), 1, questIndex, ownedLookup, isTools ? slotIndex : -1)
                + UsedToward(line, stepName, slotIndex, row, need));
        }
    }

    private const uint ZodiacWeaponTakenAt = 4;
    private const uint SuperiorEnchantedInk = 7885;
    private const uint Pneumite = 16933;

    private static uint[] NovusOf(RelicLine line, int slot) =>
        line.RelicId(slot, line.Steps.IndexOf("Novus")) is var novus && slot < line.JobList.Count && line.JobList[slot] == "PLD" ? [novus, HolyShieldNovus] : [novus];

    // Materials a job has used up already (melded, infused or handed in), which no bag shows any more.
    private uint UsedToward(RelicLine line, string stepName, int slot, ExpansionMaterialRow row, uint need)
    {
        var item = row.MaterialIds.FirstOrDefault();
        switch (line.CollectType, stepName)
        {
            case ("A Relic Reborn", "Relic") when row.ObtainVia != "Tomestones":
                return QuestSequence(ZodiacQuest(line, slot)) >= ZodiacWeaponTakenAt ? need
                    : row.Obtain != "craft" && ZodiacBaseWeapon(slot) is var weapon ? (uint)ZodiacProgress.Melded(weapon, item) : 0;
            case ("A Relic Reborn", "Novus"):
                var scroll = ZodiacProgress.Scroll(NovusOf(line, slot));
                return item == Alexandrite ? (uint)scroll.Infused : item == SuperiorEnchantedInk && scroll.Held ? need : 0;
            case ("Anima Weapons", "Complete") when item == Pneumite
                && catalog.QuestsFor(line.CollectType, stepName) is { ItemQuests: [{ } soulstone, ..], Repeatable: [var upgrade, ..] }:
                return GetOnCharacterItemCount(soulstone.Item) > 0 || QuestSequence(upgrade) > soulstone.FromSequence ? need : 0;
            default:
                return 0;
        }
    }

    private uint ZodiacQuest(RelicLine line, int slot) => catalog.QuestsFor(line.CollectType, "Relic")?.ForSlot(slot).OneTime.FirstOrDefault() ?? 0;

    private uint ZodiacBaseWeapon(int slot) => data.Expansions["ARR"].Materials
        .FirstOrDefault(row => row is { Step: "Relic", Obtain: "craft" } && slot < row.Jobs.Count && row.Jobs[slot] == true)?.MaterialIds.FirstOrDefault() ?? 0;

    // Gerolt only takes the weapon with both materia melded.
    private string? ZodiacMelding(RelicLine line, string stepName, int slot)
    {
        if (line.CollectType != "A Relic Reborn" || stepName != "Relic" || QuestSequence(ZodiacQuest(line, slot)) >= ZodiacWeaponTakenAt)
        {
            return null;
        }

        var weapon = ZodiacBaseWeapon(slot);
        var materia = GetStepItems(line, stepName, slot).FirstOrDefault(item => item.Obtain != "craft" && item.ObtainVia != "Tomestones");
        return materia.ItemId != 0 && ZodiacProgress.Melded(weapon, materia.ItemId) < materia.Need
            ? Loc.Format(RelicsStrings.RunnerMeldMateria, $"{materia.Need:N0} × {materia.Name}", ItemDisplayNames.Resolve(weapon, string.Empty))
            : null;
    }

    private void DrawStepQuestRewards(string configKey, IReadOnlyList<ShoppingQuestRewardRow> rewards)
    {
        var ownedCount = rewards.Count(row => row.Owned > 0);
        DrawQuestRewardsSection(
            configKey,
            rewards,
            Loc.Format(RelicsStrings.PrefarmedQuestRewards, ownedCount, rewards.Count),
            RelicsStrings.OwningTheseCreditsTheirTurnInMaterialsBelowForOneUpgrade,
            ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg,
            ownedColumnWidth: 52,
            showResolvedTooltip: false);
    }

    private static string? NoteForDiscipline(string? note, int slotIndex)
    {
        if (string.IsNullOrEmpty(note) || !note.Contains("[[", StringComparison.Ordinal))
        {
            return note;
        }

        var wanted = slotIndex switch
        {
            >= 0 and <= 7 => "[[Crafters]]",
            8 or 9 => "[[Gatherers]]",
            10 => "[[Fisher]]",
            var _ => null
        };

        var firstTag = note.IndexOf("[[", StringComparison.Ordinal);
        var intro = note[..firstTag].Trim();

        if (wanted is null)
        {
            return intro;
        }

        var start = note.IndexOf(wanted, StringComparison.Ordinal);
        if (start < 0 && wanted == "[[Fisher]]")
        {
            // Some tool notes only split crafters and gatherers; the Fisher follows the gatherer advice there.
            wanted = "[[Gatherers]]";
            start = note.IndexOf(wanted, StringComparison.Ordinal);
        }

        if (start < 0)
        {
            return intro;
        }

        start += wanted.Length;
        var end = note.IndexOf("[[", start, StringComparison.Ordinal);
        var section = (end < 0 ? note[start..] : note[start..end]).Trim();
        return string.IsNullOrEmpty(intro) ? section : $"{intro}\n\n{section}";
    }

    private int VisibleTierCount(RelicLine line) => line.EffectiveTierCount(config.HidePhyseosRelics);

    private int CurrentStepTier(RelicLine line, int slotIndex, RelicOwnership ownership)
    {
        var tiers = VisibleTierCount(line);
        for (var tier = 0; tier < tiers; tier++)
        {
            if (!ownership.IsStepDoneOrManual(line, slotIndex, tier))
            {
                return tier;
            }
        }

        return tiers;
    }

    private void DrawLucisSalvagerHint(RelicLine line, int slotIndex)
    {
        if (!LucisToolShortcut.Applies(line))
        {
            return;
        }

        var ownership = GetOwnership();
        if (ownership.IsStepDoneOrManual(line, slotIndex, line.TierCount - 1))
        {
            return;
        }

        ImGui.PushTextWrapPos(0f);
        if (LucisToolShortcut.IsUnlocked(line, ownership, slotIndex))
        {
            ImGui.TextColored(
                GoodColor,
                Loc.Format(RelicsStrings.SkipTheGrindBuyThisLucisToolFromACalamitySalvagerForGil, LucisToolShortcut.SalvagerGil));
            ImGui.TextColored(
                MutedColor,
                RelicsStrings.CalamitySalvagerPurchaseJobSpecificGearPurchaseLv50ArmsAndToolsAlsoNeedsThisClassLevel50ClassQuest);
        }
        else
        {
            var category = LucisToolShortcut.CategoryFor(slotIndex);
            var first = LucisToolShortcut.FirstSlot(line, ownership, category, config.LucisFirstJob.GetValueOrDefault(category));
            var jobs = line.JobList;
            ImGui.TextColored(
                MutedColor,
                first == slotIndex || first < 0 || first >= jobs.Count
                    ? Loc.Format(RelicsStrings.TipOnceLucisToolIsDoneSalvagerSellsOtherCategoryLucisToolsForGilEach, LucisCategoryLabel(category), LucisToolShortcut.SalvagerGil)
                    : Loc.Format(RelicsStrings.MaterialsCountsJobToolAsFirstCategoryLucisThenBuyThisToolForGil, GameText.Job(jobs[first]), LucisCategoryLabel(category), LucisToolShortcut.SalvagerGil));
        }

        ImGui.PopTextWrapPos();
        ImGui.Spacing();
    }

    private bool IsStepUnlockedOnAnyJob(RelicLine line, string stepName)
    {
        var ownership = GetOwnership();
        for (var tier = 0; tier < line.TierCount; tier++)
        {
            if (!string.Equals(line.StepName(tier), stepName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            for (var slot = 0; slot < line.Jobs; slot++)
            {
                if (ownership.IsStepDoneOrManual(line, slot, tier))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private readonly record struct StepItem
    (
        string Name,
        string? Where,
        uint Need,
        uint OwnedInventory,
        uint OwnedQuestCredit,
        bool Resolved,
        int Depth = 0,
        bool IsCraftProduct = false,
        bool IsPrecraft = false,
        bool IsScrip = false,
        string? Obtain = null,
        string? ObtainVia = null,
        uint ItemId = 0,
        bool OneTime = false,
        uint UnlockQuest = 0,
        bool Hq = false,
        IReadOnlyList<uint>? ItemIds = null)
    {
        public uint Owned => OwnedInventory + OwnedQuestCredit;
    }
}
