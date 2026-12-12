using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Materials;
using RelicTracker.Resources.Overview;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private enum MaterialGroup { Buy, Craft, Gather, Duties }

    // The relic Materials shows: the one picked here, else the one open on Collection, else the first.
    private (string Expansion, string Name) MaterialsSelection()
    {
        bool Exists(string expansion, string name) =>
            catalog.LinesFor(expansion).Any(line => line.CollectType == name) || catalog.ArmorLinesFor(expansion).Any(armor => armor.LineName == name);

        if (config.TrackerLineFilter.Length > 0 && Exists(config.SelectedExpansionId, config.TrackerLineFilter))
        {
            return (config.SelectedExpansionId, config.TrackerLineFilter);
        }

        if (Exists(config.DetailExpansionId, config.DetailCollectType))
        {
            return (config.DetailExpansionId, config.DetailCollectType);
        }

        var first = catalog.LinesFor(config.SelectedExpansionId).Select(line => line.CollectType)
            .Concat(catalog.ArmorLinesFor(config.SelectedExpansionId).Select(armor => armor.LineName)).FirstOrDefault();
        if (first is not null)
        {
            return (config.SelectedExpansionId, first);
        }

        return catalog.Lines.FirstOrDefault() is { } line ? (line.Expansion, line.CollectType) : (string.Empty, string.Empty);
    }

    private void DrawMaterialsList((string Expansion, string Name) selection)
    {
        var ownership = GetOwnership();
        var ownedLookup = CreateOwnedLookup();
        var statuses = GetStatuses();
        foreach (var (title, tools) in new[] { (OverviewStrings.Weapons, false), (OverviewStrings.Tools, true) })
        {
            var lines = statuses.Where(status => ExpansionNames.IsTools(status.Line.Expansion) == tools).Select(status => status.Line).ToArray();
            if (lines.Length == 0)
            {
                continue;
            }

            DrawGroupHeader(title);
            foreach (var line in lines)
            {
                DrawMaterialsEntry(line.Expansion, line.CollectType, line.RelicIds.FirstOrDefault(id => id != 0), LineShortCount(line, ownedLookup), selection);
            }
        }

        var armors = catalog.Expansions.SelectMany(catalog.ArmorLinesFor).ToArray();
        if (armors.Length > 0)
        {
            DrawGroupHeader(OverviewStrings.Armor);
            foreach (var armor in armors)
            {
                DrawMaterialsEntry(armor.Expansion, armor.LineName, armor.AllTiers.SelectMany(tier => tier.PieceIds).FirstOrDefault(id => id != 0),
                    ArmorShortCount(armor, ownedLookup, ownership), selection);
            }
        }
    }

    private void DrawMaterialsEntry(string expansion, string name, uint itemId, int shortCount, (string Expansion, string Name) selection)
    {
        using var id = ImRaii.PushId($"{expansion}/{name}");
        var size = ImGui.GetFrameHeight();
        DrawSeriesIcon(itemId, size);
        ImGui.SameLine();
        var label = shortCount == 0 ? "✓" : Loc.Format(MaterialsStrings.CountShort, shortCount);
        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(label).X;
        if (ImGui.Selectable(GameText.Name(name) + "##materials_entry", selection == (expansion, name), ImGuiSelectableFlags.None, new(0, size)))
        {
            config.SelectedExpansionId = expansion;
            config.TrackerLineFilter = name;
            config.OnSettingChanged();
            materialFilter = string.Empty;
        }

        ImGui.SameLine(right);
        ImGui.TextColored(shortCount == 0 ? GoodColor : ShortColor, label);
    }

    private void DrawMaterialsPage((string Expansion, string Name) selection)
    {
        if (DrawCatalogLoadError())
        {
            return;
        }

        var (expansion, name) = selection;
        var line = catalog.LinesFor(expansion).FirstOrDefault(candidate => candidate.CollectType == name);
        var armor = line is null ? catalog.ArmorLinesFor(expansion).FirstOrDefault(candidate => candidate.LineName == name) : null;
        if (line is null && armor is null)
        {
            return;
        }

        ImGui.TextColored(HeaderColor, GameText.Name(name));
        ImGui.SameLine();
        ImGui.TextColored(MutedColor, GameText.Expansion(expansion));
        float controlWidth = Math.Min(208, (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) / 2);
        ImGui.SetNextItemWidth(controlWidth);
        ImGui.InputTextWithHint("##MaterialSearch", MaterialsStrings.FindAMaterial, ref materialFilter, 128);
        ImGui.SameLine();
        bool showOwned = !config.HideCompleteMaterials;
        if (ImGui.Checkbox(MaterialsStrings.IncludeReadyItems + "##include_ready_items", ref showOwned))
        {
            config.HideCompleteMaterials = !showOwned;
            config.OnSettingChanged();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(MaterialsStrings.AlsoShowMaterialsYouAlreadyHaveEnoughOf);
        }

        EndStickyHeader();
        using var pane = ImRaii.Child($"##MaterialsPage_{expansion}_{name}", new(0, -1), false);
        if (!pane)
        {
            return;
        }

        DrawKnightshopperStatus();
        var ownedLookup = CreateOwnedLookup();
        var query = materialFilter.Trim();
        if (line is not null)
        {
            DrawLucisFirstJobPicker(expansion, name);
            DrawRelicMaterials(line, ownedLookup, query);
        }
        else
        {
            DrawArmorPlan(armor!, ownedLookup, query);
        }
    }

    private void DrawRelicMaterials(RelicLine line, Func<uint, uint> ownedLookup, string query)
    {
        var expansionId = line.Expansion;
        var statuses = TrackerStatuses(expansionId, line.CollectType);
        var materials = MergeByMaterial(GetTrackerShoppingMaterials(expansionId, line.CollectType, ownedLookup));
        var visible = materials.Where(row =>
            (!config.HideCompleteMaterials || !row.Resolved || row.Short > 0)
            && (Matches(row.DisplayMaterial, query) || Matches(row.Material, query)
                || Matches(row.Step, query) || row.ForSteps.Any(step => Matches(step, query)))).ToArray();

        var perWeapon = visible.Where(row => !row.OneTime).ToArray();
        var buy = perWeapon.Where(HasBuyOrTradeOption).ToArray();
        var craft = perWeapon.Where(row => row.Obtain == "craft" || row.Craftable).ToArray();
        var gather = perWeapon.Where(row => row.Obtain is "gather" or "fish").ToArray();
        var content = perWeapon.Where(row => !IsBuyOrTrade(row) && row.Obtain is not ("craft" or "gather" or "fish")).ToArray();
        var unlocks = visible.Where(row => row.OneTime).ToArray();
        var rewards = GetPrefarmRewards(expansionId, statuses, ownedLookup)
            .Where(reward => Matches(reward.DisplayMaterial, query) || Matches(reward.Material, query)
                || Matches(reward.CatalogStep, query)).ToArray();

        // Quest objectives still matter after all the items for an unlock are in the player's bags.
        var pendingUnlocks = statuses
            .SelectMany(status => Enumerable.Range(0, status.TierCount)
                .Where(tier => status.ReachedPerStep[tier] == 0)
                .Select(tier => (Series: status.Line.CollectType, Step: status.Line.StepName(tier))))
            .Where(task => unlocks.Any(row => row.ForSteps.Contains(task.Step))
                || (Matches(task.Step, query) && UnlockInstructions(task.Series, task.Step).Any()))
            .ToArray();
        var stages = StagesLeft(statuses, query);

        if (perWeapon.Length == 0 && pendingUnlocks.Length == 0 && stages.Count == 0 && rewards.Length == 0)
        {
            ImGui.TextUnformatted(query.Length == 0 ? MaterialsStrings.NoMaterialsOrQuestsLeftToShow : MaterialsStrings.NoMatchingMaterialsOrQuests);
            return;
        }

        using var tabs = ImRaii.TabBar("##material_groups");
        if (!tabs)
        {
            return;
        }

        DrawMaterialTab(MaterialGroup.Buy, MaterialsStrings.BuyAndTrade, buy, line);
        DrawMaterialTab(MaterialGroup.Craft, MaterialsStrings.Craft, craft, line);
        DrawMaterialTab(MaterialGroup.Gather, MaterialsStrings.GatherAndFish, gather, line);
        if (content.Length > 0 || rewards.Length > 0)
        {
            using var tab = ImRaii.TabItem(TabLabel(MaterialsStrings.CollectFromContent, ShortCount(content)));
            if (tab)
            {
                DrawMaterialGroup(MaterialGroup.Duties, content, line);
                if (rewards.Length > 0)
                {
                    DrawQuestRewardsSubsection($"{expansionId}|PlanRewards", rewards);
                }
            }
        }

        if (pendingUnlocks.Length > 0)
        {
            using var tab = ImRaii.TabItem(TabLabel(MaterialsStrings.OneTimeUnlocks, ShortCount(unlocks)));
            if (tab)
            {
                DrawUnlockTasks(line, pendingUnlocks, unlocks);
            }
        }

        if (stages.Count > 0)
        {
            using var tab = ImRaii.TabItem(TabLabel(MaterialsStrings.StagesLeft, stages.Count));
            if (tab)
            {
                DrawStagesLeft(line, stages);
            }
        }
    }

    private static string TabLabel(string title, int count) => count > 0 ? $"{title} ({count})###{title}" : $"{title}###{title}";

    private static int ShortCount(IEnumerable<ShoppingMaterialRow> rows) => rows.Count(row => row.Resolved && row.Short > 0);

    private void DrawMaterialTab(MaterialGroup group, string title, IReadOnlyList<ShoppingMaterialRow> rows, RelicLine line)
    {
        if (rows.Count == 0)
        {
            return;
        }

        using var tab = ImRaii.TabItem(TabLabel(title, ShortCount(rows)));
        if (tab)
        {
            DrawMaterialGroup(group, rows, line);
        }
    }

    private void DrawGroupSummary(int shortCount)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(shortCount > 0 ? ShortColor : GoodColor, shortCount > 0 ? Loc.Format(MaterialsStrings.CountShort, shortCount) : "✓");
    }

    private void DrawMaterialGroup(MaterialGroup group, IReadOnlyList<ShoppingMaterialRow> rows, RelicLine line)
    {
        using var id = ImRaii.PushId(group.ToString());
        DrawGroupSummary(ShortCount(rows));
        DrawGroupActions(group, rows, line, GroupTitle(group));
        foreach (var row in rows.OrderBy(row => row.Resolved && row.Short == 0))
        {
            DrawMaterialRow(row, group == MaterialGroup.Buy);
        }
    }

    private static string GroupTitle(MaterialGroup group) => group switch
    {
        MaterialGroup.Buy => MaterialsStrings.BuyAndTrade,
        MaterialGroup.Craft => MaterialsStrings.Craft,
        MaterialGroup.Gather => MaterialsStrings.GatherAndFish,
        _ => MaterialsStrings.CollectFromContent,
    };

    private void DrawGroupActions(MaterialGroup group, IReadOnlyList<ShoppingMaterialRow> rows, RelicLine line, string title)
    {
        var scope = GameText.Name(line.CollectType);
        switch (group)
        {
            case MaterialGroup.Buy:
                DrawBuyActions(rows, line.CollectType, $"{scope}: {title}");
                break;
            case MaterialGroup.Craft when ExpansionNames.IsTools(line.Expansion):
                if (rows.Any(row => row.Short > 0))
                {
                    DrawWrapped(MutedColor, MaterialsStrings.ToolCraftsFromStage);
                }

                break;
            case MaterialGroup.Craft when rows.Any(row => row.Short > 0):
                if (!ArtisanIpc.SupportsRelicToolLists)
                {
                    DrawSetUpButton("Artisan");
                    break;
                }

                var steps = rows.Where(row => row.Short > 0).SelectMany(row => row.ForSteps).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Where(step => !ArtisanIpc.IsPerJobStep(step) && ArtisanIpc.TryGetRelicToolListId(step, ArtisanIpc.AllClassesSlot, out _))
                    .ToArray();
                if (steps.Length > 0)
                {
                    DrawRunButton(MaterialsStrings.CraftAll, $"{scope}: {title}", () => [.. steps.Select(CraftStepAction)]);
                }

                break;
            case MaterialGroup.Gather:
                var missing = rows.Where(row => row.Resolved && row.Short > 0 && PrimaryItemId(row) != 0 && !(row.Obtain == "fish" && IsExchangeCollectable(line, row))).ToArray();
                if (missing.Any(row => row.Obtain == "gather") && !GatherChillIpc.IsReady && GatherChillIpc.IsInstalled)
                {
                    DrawSetUpButton("Gather & Chill");
                }

                if (missing.Any(row => row.Obtain == "fish") && !WahToolsIpc.IsReady)
                {
                    DrawSetUpButton("WahTools");
                }

                var runnable = missing.Where(row => row.Obtain == "fish" ? WahToolsIpc.IsReady : GatherChillIpc.IsReady && GatherChillIpc.CanGather(PrimaryItemId(row))).ToArray();
                if (runnable.Length > 0)
                {
                    DrawRunButton(MaterialsStrings.GatherAll, $"{scope}: {title}", () => [.. runnable.Select(GatherAction)]);
                }

                break;
        }
    }

    private void DrawBuyActions(IReadOnlyList<ShoppingMaterialRow> rows, string listScope, string runTitle, string? listPurpose = null)
    {
        if (!KnightshopperIpc.IsReady)
        {
            if (rows.Any(row => row.Short > 0 && KnightshopperIpc.TryParseCurrency(row.Obtain == "buy" ? row.ObtainVia : row.BuyAlternative, out _)))
            {
                DrawSetUpButton("Knightshopper");
            }

            return;
        }

        var groups = GroupKnightshopperPurchases(rows);
        if (groups.Count == 0)
        {
            return;
        }

        DrawRunButton(MaterialsStrings.BuyAll, runTitle, () => [.. groups.Select(pair => BuyAction(pair.Key, pair.Value))]);
        ImGui.SameLine();
        DrawKnightshopperSaveAllButton(groups, listScope, listPurpose);
    }

    private void DrawRunButton(string label, string runTitle, Func<List<StepAction>> actions)
    {
        ImGui.SameLine();
        using (ImRaii.Disabled(stepRunner.IsRunning))
        {
            if (ImGui.SmallButton(label + "##run_" + label))
            {
                var planned = actions();
                if (planned.Count > 0)
                {
                    chainLine = null;
                    stepRunnerTitle = runTitle;
                    StartRun($"materials|{runTitle}", planned, []);
                }
            }
        }

        if (stepRunner.IsRunning && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(RelicsStrings.RunnerAnotherStepIsRunning);
        }
    }

    private void DrawSetUpButton(string helper)
    {
        ImGui.SameLine();
        if (ImGui.SmallButton(Loc.Format(RelicsStrings.SetUpHelper, helper) + "##setup_" + helper))
        {
            OpenHelpers();
        }
    }

    private static StepAction BuyAction(KnightshopperCurrency currency, IReadOnlyList<KnightshopperPurchase> items)
    {
        var targets = KnightshopperTargets(items);
        return new(
            Loc.Format(RelicsStrings.RunnerBuy, string.Join(", ", items.Select(item => item.Name)), KnightshopperIpc.CurrencyLabel(currency)),
            () => KnightshopperIpc.TryStartItems(currency, targets, out var message) ? null : message,
            () => KnightshopperIpc.IsBusy() || KnightshopperIpc.GetActiveStatus() is { IsFinished: false },
            () => targets.All(target => GetOnCharacterItemCount(target.ItemId) >= target.Quantity),
            () => KnightshopperIpc.CancelActive());
    }

    // Artisan's list decides how much it makes, so the action is done once the list has run.
    private static StepAction CraftStepAction(string step)
    {
        var started = false;
        return new(
            Loc.Format(MaterialsStrings.CraftStepWithArtisan, GameText.Name(step)),
            () =>
            {
                started = true;
                return ArtisanIpc.TryStartRelicToolList(step, ArtisanIpc.AllClassesSlot, out var error) ? null : error ?? MaterialsStrings.ArtisanDidntStartTheList;
            },
            ArtisanIpc.IsBusy,
            () => started,
            () => { });
    }

    private bool IsExchangeCollectable(RelicLine line, ShoppingMaterialRow row) =>
        row.ForSteps.Any(step => Enumerable.Range(0, line.JobList.Count).Any(slot => ExchangeSourceFor(line, step, slot, [PrimaryItemId(row)]) is not null));

    private int LineShortCount(RelicLine line, Func<uint, uint> ownedLookup)
    {
        RefreshShoppingCache();
        if (!cachedLineShort.TryGetValue(line.CollectType, out var count))
        {
            cachedLineShort[line.CollectType] = count = MergeByMaterial(GetTrackerShoppingMaterials(line.Expansion, line.CollectType, ownedLookup)).Count(row => row.Resolved && row.Short > 0);
        }

        return count;
    }

    private StepAction GatherAction(ShoppingMaterialRow row)
    {
        var itemId = PrimaryItemId(row);
        var amount = row.Short;
        var done = HaveAll([row]);
        var what = $"{amount:N0} × {row.DisplayMaterial}";
        return row.Obtain == "fish"
            ? new(Loc.Format(RelicsStrings.RunnerFish, what),
                () => WahToolsIpc.TryCatch(itemId, amount, out var error) ? null : error,
                WahToolsIpc.IsBusy, done, WahToolsIpc.StopOurs, WahToolsIpc.ReleaseIfOurs)
            : new(Loc.Format(RelicsStrings.RunnerGather, what),
                () => GatherChillIpc.TryStartJob(itemId, amount, out var error) ? null : error,
                GatherChillIpc.IsOwnJobActive, done, () => GatherChillIpc.TryCancelJob(out _));
    }

    // Done once every row's item reaches the count it was short of when the run was planned.
    private Func<bool> HaveAll(IEnumerable<ShoppingMaterialRow> rows)
    {
        (uint ItemId, uint Target)[] targets = [.. rows.Select(row => (PrimaryItemId(row), row.OwnedInventory + row.Short)).Where(target => target.Item1 != 0)];
        return () => targets.All(target => CreateOwnedLookup()(target.ItemId) >= target.Target);
    }

    private void DrawMaterialRow(ShoppingMaterialRow row, bool showBuySource)
    {
        var source = data.MaterialSources.TryGetValue(row.Material, out var location)
            ? string.IsNullOrWhiteSpace(row.ObtainVia) || location.Contains(row.ObtainVia, StringComparison.OrdinalIgnoreCase)
                ? DataText.Get("material_sources", location, row.Material)
                : Loc.Format(MaterialsStrings.LocationVia, DataText.Get("material_sources", location, row.Material),
                    row.Obtain == "trade" ? row.ObtainLabel : GameText.Name(row.ObtainVia))
            : row.ObtainLabel;
        if (showBuySource && row.BuyAlternative is { } currency)
        {
            source = VendorAlternativeUnlocked(row) ? Loc.Format(MaterialsStrings.NpcShopCurrency, GameText.Name(currency)) : Loc.Format(MaterialsStrings.NpcShopCurrencyQuestUnlockRequired, GameText.Name(currency));
        }

        var ready = row.Resolved && row.Short == 0;
        var state = row.Resolved ? ready ? MaterialsStrings.Ready : Loc.Format(MaterialsStrings.CountLeft, row.Short) : Loc.Format(MaterialsStrings.CountNeeded, row.Need);
        using var id = ImRaii.PushId(row.Material);
        ImGui.Separator();
        DrawSeriesIcon(PrimaryItemId(row), ImGui.GetFrameHeight());
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(ready ? GoodColor : ShortColor, state);
        ImGui.SameLine();
        ImGui.TextUnformatted(row.DisplayMaterial);
        string?[] parts =
        [
            row.Resolved ? Loc.Format(RelicsStrings.NeedHave, row.Need, row.OwnedInventory) : MaterialsStrings.InventoryCouldNotBeMatchedForThisItem,
            source,
            row.OwnedQuestCredit > 0 ? Loc.Format(MaterialsStrings.CoveredByQuestRewards, row.OwnedQuestCredit) : null,
            showBuySource && row.Purchase is { Unit: > 0 } ? PurchaseSummary(row) : null,
            row.ForSteps.Count > 0 ? Loc.Format(MaterialsStrings.NeededForSteps, string.Join(", ", row.ForSteps.Select(GameText.Name))) : null,
        ];
        DrawWrapped(MutedColor, string.Join(" · ", parts.Where(part => !string.IsNullOrWhiteSpace(part))));
    }

    private void DrawUnlockTasks(RelicLine line, IReadOnlyList<(string Series, string Step)> pendingUnlocks, IReadOnlyList<ShoppingMaterialRow> rows)
    {
        using var id = ImRaii.PushId("unlocks");
        DrawGroupSummary(ShortCount(rows));
        DrawBuyActions(rows.Where(HasBuyOrTradeOption).ToArray(), line.CollectType,
            $"{GameText.Name(line.CollectType)}: {MaterialsStrings.OneTimeUnlocks}", "one-time unlocks");
        DrawGroupActions(MaterialGroup.Craft, rows.Where(row => row.Obtain == "craft" || row.Craftable).ToArray(), line, MaterialsStrings.OneTimeUnlocks);
        DrawGroupActions(MaterialGroup.Gather, rows.Where(row => row.Obtain is "gather" or "fish").ToArray(), line, MaterialsStrings.OneTimeUnlocks);
        DrawWrapped(MutedColor, MaterialsStrings.CompleteEachUnlockOnceToUpgradeAllJobs);
        foreach (var (series, step) in pendingUnlocks)
        {
            using var stepId = ImRaii.PushId($"{series}/{step}");
            ImGui.Spacing();
            ImGui.TextColored(RelicTheme.GoldBright, GameText.Name(step));
            foreach (var instruction in UnlockInstructions(series, step))
            {
                DrawWrapped(RelicTheme.Ivory, instruction);
            }

            foreach (var row in rows.Where(row => row.ForSteps.Contains(step)).OrderBy(row => row.Resolved && row.Short == 0))
            {
                DrawMaterialRow(row, true);
            }
        }
    }

    private List<(string Step, int Tier, int JobsLeft)> StagesLeft(IReadOnlyList<RelicLineStatus> statuses, string query)
    {
        var ownership = GetOwnership();
        List<(string Step, int Tier, int JobsLeft)> stages = [];
        foreach (var (status, tiers, skipped) in UnfinishedSteps(statuses, ownership))
        {
            foreach (var tier in tiers)
            {
                var step = status.Line.StepName(tier);
                var jobsLeft = Enumerable.Range(0, status.Line.Jobs)
                    .Count(slot => !skipped.Contains(slot) && !ownership.IsStepDoneOrManual(status.Line, slot, tier));
                if (jobsLeft > 0 && (query.Length == 0 || Matches(step, query)))
                {
                    stages.Add((step, tier, jobsLeft));
                }
            }
        }

        return stages;
    }

    private void DrawStagesLeft(RelicLine line, IReadOnlyList<(string Step, int Tier, int JobsLeft)> stages)
    {
        using var id = ImRaii.PushId("stages_left");
        foreach (var (step, tier, jobsLeft) in stages)
        {
            ImGui.Separator();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Loc.Format(MaterialsStrings.ActivityJobsLeft, GameText.Name(step), Plural(jobsLeft, "job")));
            ImGui.SameLine();
            if (ImGui.SmallButton(MaterialsStrings.OpenStage + "##open_" + tier))
            {
                OpenTo(new RelicItemTarget(RelicTrackerDestinationTab.Relic, line.Expansion, line.CollectType));
                inspectedRelic = (line.CollectType, config.DetailJob, CharacterScope.CurrentContentId);
                inspectedTier = tier;
            }
        }
    }

    private static bool IsBuyOrTrade(ShoppingMaterialRow row) => row.Obtain is "buy" or "trade";

    private static bool HasBuyOrTradeOption(ShoppingMaterialRow row) => IsBuyOrTrade(row) || row.BuyAlternative is not null;

    private IEnumerable<string> UnlockInstructions(string series, string step) =>
        ChecklistLines(catalog.StepChecklist(series, step))
            .Where(line => line.StartsWith("Once: ", StringComparison.Ordinal))
            .Select(line => Sentence(line[6..]));

    private (ArmorCostRow Cost, string Currency, uint Inventory, uint Credit, uint Remaining)[] ArmorTierCosts(
        ArmorLine armor, ArmorSet set, ArmorTier tier, IEnumerable<ArmorCostRow> costs, Func<uint, uint> ownedLookup, RelicOwnership ownership) =>
    [
        .. costs.Where(cost => cost.CollectType == tier.CollectType).Select(cost =>
        {
            uint inventory = ownedLookup(cost.CurrencyId);
            uint credit = ArmorCostCalculator.ArmorPieceCredit(armor, set, tier, cost, ownedLookup, ownership);
            uint owned = inventory + credit;
            return (cost, ItemDisplayNames.Resolve(cost.CurrencyId, cost.Currency), inventory, credit, cost.AllTotal > owned ? cost.AllTotal - owned : 0u);
        }),
    ];

    private int ArmorShortCount(ArmorLine armor, Func<uint, uint> ownedLookup, RelicOwnership ownership)
    {
        RefreshShoppingCache();
        if (!cachedArmorShort.TryGetValue(armor.LineName, out var count))
        {
            cachedArmorShort[armor.LineName] = count = data.ArmorCosts.TryGetValue(armor.Expansion, out var costs)
                ? armor.Sets.SelectMany(set => set.Tiers.SelectMany(tier => ArmorTierCosts(armor, set, tier, costs, ownedLookup, ownership))).Count(row => row.Remaining > 0)
                : 0;
        }

        return count;
    }

    private void DrawArmorPlan(ArmorLine armor, Func<uint, uint> ownedLookup, string query)
    {
        if (!data.ArmorCosts.TryGetValue(armor.Expansion, out var costs))
        {
            ImGui.TextUnformatted(MaterialsStrings.NoArmorCostsAreAvailable);
            return;
        }

        var ownership = GetOwnership();
        using var armourScope = ImRaii.PushId(armor.LineName);
        bool canShop = KnightshopperIpc.IsReady && armor.Expansion == "DT" && armor.LineName == "Phantom Armor";

        bool any = false;
        foreach (var set in armor.Sets)
        {
            bool drewSet = false;
            foreach (var tier in set.Tiers)
            {
                string tierName = $"{set.Name} {tier.Label}";
                var tierCosts = ArmorTierCosts(armor, set, tier, costs, ownedLookup, ownership)
                    .Where(row => Matches(tierName, query) || Matches(row.Currency, query) || Matches(row.Cost.CollectType, query))
                    .ToArray();
                var purchases = canShop && (Matches(tierName, query) || tierCosts.Length > 0)
                    ? GetPhantomArmorPurchases(armor, set, tier, ownership, ownedLookup)
                    : [];
                var visibleCosts = tierCosts.Where(row =>
                    !config.HideCompleteMaterials || row.Remaining > 0).ToArray();
                if (visibleCosts.Length == 0 && purchases.Count == 0)
                {
                    continue;
                }

                if (!drewSet)
                {
                    ImGui.Spacing();
                    var heading = set.Name switch
                    {
                        ArmorCostCalculator.ArcanautsSet => Loc.Format(MaterialsStrings.SetAtSouthHorn, GameText.Name(set.Name)),
                        ArmorCostCalculator.PhantomVisionSet => Loc.Format(MaterialsStrings.SetAtNorthHorn, GameText.Name(set.Name)),
                        _ => GameText.Name(set.Name),
                    };
                    ImGui.TextColored(HeaderColor, heading);
                    drewSet = true;
                }

                any = true;
                int have = ownership.OwnedPieceCount(tier.CollectType, tier.Pieces);
                using var tierId = ImRaii.PushId(tier.CollectType);
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(RelicTheme.GoldBright, Loc.Format(MaterialsStrings.TierPieceCount, GameText.Name(tier.Label), have, tier.Pieces));
                if (purchases.Count > 0)
                {
                    DrawRunButton(MaterialsStrings.BuyAll, $"{GameText.Name(armor.LineName)}: {tierName}",
                        () => [BuyAction(KnightshopperCurrency.OccultCrescent, purchases)]);
                    ImGui.SameLine();
                    DrawPhantomArmorShoppingButton(armor, set, tier, purchases);
                }

                foreach (var row in visibleCosts)
                {
                    using var id = ImRaii.PushId(row.Cost.Currency);
                    ImGui.Separator();
                    DrawSeriesIcon(row.Cost.CurrencyId, ImGui.GetFrameHeight());
                    ImGui.SameLine();
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextColored(row.Remaining == 0 ? GoodColor : ShortColor,
                        row.Remaining == 0 ? MaterialsStrings.Ready : Loc.Format(MaterialsStrings.CountLeft, row.Remaining));
                    ImGui.SameLine();
                    ImGui.TextUnformatted(row.Currency);
                    string?[] parts =
                    [
                        ArmorCostPerPiece(row.Cost),
                        Loc.Format(MaterialsStrings.TotalCostInventoryCoveredByOwnedPieces, row.Cost.AllTotal, row.Inventory, row.Credit),
                        string.IsNullOrWhiteSpace(row.Cost.Note) ? null : DataText.Get("armor_notes", row.Cost.Note, row.Cost.CollectType, row.Cost.Currency),
                    ];
                    DrawWrapped(MutedColor, string.Join(" · ", parts.Where(part => !string.IsNullOrWhiteSpace(part))));
                }

                ImGui.Spacing();
            }
        }

        if (!any)
        {
            ImGui.TextUnformatted(query.Length == 0 ? MaterialsStrings.NoArmorCostsLeftToShow : MaterialsStrings.NoMatchingArmorTiersOrCurrencies);
        }
    }

    private static string ArmorCostPerPiece(ArmorCostRow cost)
    {
        var prices = cost.SlotPrices;
        if (prices.Contains(0u))
        {
            return Loc.Format(MaterialsStrings.CountPerMatchingPiece, prices.Max());
        }

        return prices[1] != prices[0]
            ? Loc.Format(MaterialsStrings.BodyOrLegsAndOtherPieces, prices[1], prices[0])
            : Loc.Format(MaterialsStrings.CountPerPiece, prices[0]);
    }

    private static ImRaii.TreeNodeDisposable DrawMaterialTask(uint itemId, string name, string state, string source, bool ready)
    {
        ImGui.Separator();
        DrawSeriesIcon(itemId, ImGui.GetFrameHeight());
        ImGui.SameLine();
        ImGui.TextColored(ready ? GoodColor : ShortColor, state);
        ImGui.SameLine();
        var detail = ImRaii.TreeNode($"{name}###details", ImGuiTreeNodeFlags.SpanAvailWidth);
        if (!string.IsNullOrWhiteSpace(source))
        {
            using var muted = ImRaii.PushColor(ImGuiCol.Text, MutedColor);
            ImGui.TextWrapped(source);
        }
        return detail;
    }
}
