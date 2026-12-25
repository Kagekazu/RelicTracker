using Genesis;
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

    private (string Expansion, string Name) MaterialsSelection()
    {
        bool Exists(string expansion, string name) =>
            catalog.LinesFor(expansion).Any(relic => relic.CollectType == name) || catalog.ArmorLinesFor(expansion).Any(armor => armor.LineName == name);

        if (config.TrackerLineFilter.Length > 0 && Exists(config.SelectedExpansionId, config.TrackerLineFilter))
        {
            return (config.SelectedExpansionId, config.TrackerLineFilter);
        }

        if (Exists(config.DetailExpansionId, config.DetailCollectType))
        {
            return (config.DetailExpansionId, config.DetailCollectType);
        }

        var first = catalog.LinesFor(config.SelectedExpansionId).Select(relic => relic.CollectType)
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
        var label = shortCount == 0 ? string.Empty : Loc.Format(MaterialsStrings.CountShort, shortCount);
        if (DrawListEntry(itemId, GameText.Name(name), null, label, MutedColor, selection == (expansion, name), done: shortCount == 0))
        {
            config.SelectedExpansionId = expansion;
            config.TrackerLineFilter = name;
            config.OnSettingChanged();
            materialFilter = string.Empty;
        }
    }

    private bool mainRunButtonDrawn;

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
        ImGui.SetNextItemWidth(Math.Min(ImGui.GetFontSize() * 12f, ImGui.GetContentRegionAvail().X));
        ImGui.InputTextWithHint("##MaterialSearch", MaterialsStrings.FindAMaterial, ref materialFilter, 128);
        WrapSameLine(true, ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize(MaterialsStrings.IncludeReadyItems).X,
            ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X);
        bool showOwned = !config.HideCompleteMaterials;
        if (Widgets.Check(MaterialsStrings.IncludeReadyItems, ref showOwned))
        {
            config.HideCompleteMaterials = !showOwned;
            config.OnSettingChanged();
        }

        Widgets.Tooltip(MaterialsStrings.AlsoShowMaterialsYouAlreadyHaveEnoughOf);

        EndStickyHeader();
        using var pane = ImRaii.Child($"##MaterialsPage_{expansion}_{name}", new(0, -1), false);
        if (!pane)
        {
            return;
        }

        mainRunButtonDrawn = false;
        DrawKnightshopperStatus();
        var ownedLookup = CreateOwnedLookup();
        var query = materialFilter.Trim();
        if (line is not null)
        {
            DrawLucisFirstJobPicker(line);
            DrawRestockButton(line);
            DrawRelicMaterials(line, ownedLookup, query);
        }
        else
        {
            DrawArmorPlan(armor!, ownedLookup, query);
        }
    }

    private void DrawRelicMaterials(RelicLine line, Func<uint, uint> ownedLookup, string query)
    {
        var status = StatusOf(line);
        var visible = MaterialsFor(line, ownedLookup).Where(row =>
            (!config.HideCompleteMaterials || !row.Resolved || row.Short > 0)
            && (Matches(row.DisplayMaterial, query) || Matches(row.Material, query)
                || Matches(row.Step, query) || row.ForSteps.Any(step => Matches(step, query)))).ToArray();

        var perWeapon = visible.Where(row => !row.OneTime).ToArray();
        var buy = perWeapon.Where(HasBuyOrTradeOption).ToArray();
        var craft = perWeapon.Where(row => row.Obtain == "craft" || row.Craftable).ToArray();
        var gather = perWeapon.Where(row => row.Obtain is "gather" or "fish").ToArray();
        var content = perWeapon.Where(row => !IsBuyOrTrade(row) && row.Obtain is not ("craft" or "gather" or "fish")).ToArray();
        var unlocks = visible.Where(row => row.OneTime).ToArray();
        var rewards = GetPrefarmRewards(status, ownedLookup)
            .Where(reward => Matches(reward.DisplayMaterial, query) || Matches(reward.Material, query)
                || Matches(reward.CatalogStep, query)).ToArray();

        var pendingUnlocks = Enumerable.Range(0, status.TierCount)
            .Where(tier => status.ReachedPerStep[tier] == 0)
            .Select(line.StepName)
            .Where(step => unlocks.Any(row => row.ForSteps.Contains(step)) || (Matches(step, query) && UnlockInstructions(line.CollectType, step).Any()))
            .ToArray();
        var stages = StagesLeft(status, query);

        if (perWeapon.Length == 0 && pendingUnlocks.Length == 0 && stages.Count == 0 && rewards.Length == 0)
        {
            ImGui.TextUnformatted(query.Length == 0 ? MaterialsStrings.NoMaterialsOrQuestsLeftToShow : MaterialsStrings.NoMatchingMaterialsOrQuests);
            return;
        }

        List<(string Title, int Count, Action Draw)> sections = [];
        void AddGroup(MaterialGroup group, IReadOnlyList<ShoppingMaterialRow> rows)
        {
            if (rows.Count > 0)
            {
                sections.Add((GroupTitle(group), ShortCount(rows), () => DrawMaterialGroup(group, rows, line)));
            }
        }

        AddGroup(MaterialGroup.Buy, buy);
        AddGroup(MaterialGroup.Craft, craft);
        AddGroup(MaterialGroup.Gather, gather);
        if (content.Length > 0 || rewards.Length > 0)
        {
            sections.Add((GroupTitle(MaterialGroup.Duties), ShortCount(content), () =>
            {
                DrawMaterialGroup(MaterialGroup.Duties, content, line);
                if (rewards.Length > 0)
                {
                    DrawQuestRewardsSubsection($"{line.Expansion}|PlanRewards", rewards);
                }
            }
            ));
        }

        if (pendingUnlocks.Length > 0)
        {
            sections.Add((MaterialsStrings.OneTimeUnlocks, ShortCount(unlocks), () => DrawUnlockTasks(line, pendingUnlocks, unlocks)));
        }

        if (stages.Count > 0)
        {
            sections.Add((MaterialsStrings.StagesLeft, stages.Count, () => DrawStagesLeft(line, stages)));
        }

        DrawSections(sections);
    }

    private string materialSection = string.Empty;

    // Not tabs: ImGui cuts off tab names that don't fit, which the German ones never did.
    private void DrawSections(IReadOnlyList<(string Title, int Count, Action Draw)> sections)
    {
        if (sections.Count == 0)
        {
            return;
        }

        var current = sections.FirstOrDefault(section => section.Title == materialSection, sections[0]);
        foreach (var (title, count, _) in sections)
        {
            var label = count > 0 ? $"{title} ({count})" : title;
            if (title != sections[0].Title)
            {
                NextButton(label);
            }

            var selected = title == current.Title;
            if (Widgets.ChoiceButton($"{label}###section_{title}", selected, selected ? AccentColor : Theme.Colors.Text))
            {
                materialSection = title;
            }
        }

        ImGui.Spacing();
        current.Draw();
    }

    private static int ShortCount(IEnumerable<ShoppingMaterialRow> rows) => rows.Count(row => row.Resolved && row.Short > 0);

    private static void DrawGroupSummary(int shortCount) =>
        Widgets.Chip(shortCount > 0 ? Loc.Format(MaterialsStrings.CountShort, shortCount) : "✓", shortCount > 0 ? Theme.Colors.Text : AccentColor);

    private void DrawMaterialGroup(MaterialGroup group, IReadOnlyList<ShoppingMaterialRow> rows, RelicLine line)
    {
        using var id = ImRaii.PushId(group.ToString());
        using var card = Widgets.Card();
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
                    Widgets.TextWrapped(MaterialsStrings.ToolCraftsFromStage, MutedColor);
                }

                break;
            case MaterialGroup.Craft when rows.Any(row => row.Short > 0):
                if (!ArtisanIpc.SupportsRelicToolLists)
                {
                    DrawSetUpButton("Artisan");
                    break;
                }

                (uint Item, bool Hq, int Short)[] wanted = [.. rows.Where(row => row.Resolved && row.Short > 0 && row.ItemId != 0)
                    .Select(row => (row.ItemId, row.Hq, (int)row.Short))];
                if (wanted.Length > 0)
                {
                    DrawRunButton(MaterialsStrings.CraftAll, $"{scope}: {title}", () => [CraftAllAction(MaterialsStrings.CraftAll, wanted)]);
                    DrawMissingForCraft([.. wanted.Select(item => (item.Item, item.Short))]);
                }

                break;
            case MaterialGroup.Gather:
                var missing = rows.Where(row => row.Resolved && row.Short > 0 && row.ItemId != 0 && (ExchangeStage(line, row) is not { } stage || CanFishFor(line, stage))).ToArray();
                if (missing.Any(row => row.Obtain == "gather") && !GatherChillIpc.IsReady && GatherChillIpc.IsInstalled)
                {
                    DrawSetUpButton("Gather & Chill");
                }

                if (missing.Any(row => row.Obtain == "fish") && !WahToolsIpc.IsReady)
                {
                    DrawSetUpButton("WahTools");
                }

                var runnable = missing.Where(row => row.Obtain == "fish" ? WahToolsIpc.IsReady && WahToolsIpc.CanCatch(row.ItemId) : GatherChillIpc.IsReady && GatherChillIpc.CanGather(row.ItemId)).ToArray();
                if (runnable.Length > 0)
                {
                    DrawRunButton(MaterialsStrings.GatherAll, $"{scope}: {title}", () =>
                    [
                        .. GatherActions([.. runnable.Where(row => row.Obtain != "fish").Select(row => new GatherTarget(row.ItemId, row.Short, ShortText(row), HaveAll([row])))]),
                        .. runnable.Where(row => row.Obtain == "fish").Select(row => ExchangeStage(line, row) is var (step, slot, source)
                            ? CollectableFishAction(line, step, slot, row.ItemId, source.MinCollectability) : FishAction(row.ItemId, row.Short, ShortText(row), HaveAll([row]))),
                    ]);
                }

                break;
        }
    }

    private void DrawBuyActions(IReadOnlyList<ShoppingMaterialRow> rows, string listScope, string runTitle, string? listPurpose = null)
    {
        if (!KnightshopperIpc.IsReady)
        {
            if (rows.Any(row => row.Short > 0 && KnightshopperIpc.CurrencyOf(row.Obtain == "buy" ? row.ObtainVia : row.BuyAlternative) is not null))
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
        DrawKnightshopperSaveAllButton(groups, listScope, listPurpose);
    }

    private const long CraftMissingRefreshMs = 5_000;
    private long craftMissingAt = long.MinValue;
    private string craftMissingKey = string.Empty;
    private List<Runner.Crafting.CraftPlan.Material> craftMissing = [];

    private void DrawMissingForCraft((uint Item, int Short)[] wanted)
    {
        var key = string.Join(",", wanted);
        if (key != craftMissingKey || Environment.TickCount64 - craftMissingAt > CraftMissingRefreshMs)
        {
            (craftMissingKey, craftMissingAt) = (key, Environment.TickCount64);
            craftMissing = [.. CraftMaterials(wanted, (ECommons.ExcelServices.Job)Svc.PlayerState.ClassJob.RowId).Where(material => material.Source == Runner.Crafting.CraftPlan.ESource.Missing)];
        }

        if (craftMissing.Count == 0)
        {
            return;
        }

        Widgets.TextWrapped(MaterialsStrings.CraftMissingTitle, MutedColor);
        foreach (var material in craftMissing)
        {
            DrawItemRow(material.ItemId, ItemDisplayNames.Resolve(material.ItemId), Loc.Format(MaterialsStrings.CountNeeded, material.Amount), false,
                Runner.Crafting.AgedParts.Sources.ContainsKey(material.ItemId) && config.AgedPartsGil < Runner.Crafting.AgedParts.Price ? MaterialsStrings.AgedPartsHint : string.Empty);
        }

        var left = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(left, left with { X = left.X + Widgets.Available }, ImGui.GetColorU32(ImGuiCol.Separator));
        ImGui.Spacing();
    }

    private void DrawRunButton(string label, string runTitle, Func<List<StepAction>> actions, bool sameLine = true)
    {
        if (sameLine)
        {
            NextButton(label);
        }

        using (ImRaii.Disabled(stepRunner.IsRunning))
        {
            var id = label + "##run_" + label;
            var clicked = mainRunButtonDrawn ? ImGui.Button(id) : Widgets.PrimaryButton(id);
            mainRunButtonDrawn = true;
            if (clicked)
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

        if (stepRunner.IsRunning)
        {
            Widgets.Tooltip(RelicsStrings.RunnerAnotherStepIsRunning, ImGuiHoveredFlags.AllowWhenDisabled);
        }
    }

    private void DrawSetUpButton(string helper)
    {
        var label = Loc.Format(RelicsStrings.SetUpHelper, helper);
        NextButton(label);
        if (ImGui.Button(label + "##setup_" + helper))
        {
            OpenHelpers();
        }
    }

    private StepAction BuyAction(KnightshopperCurrency currency, IReadOnlyList<KnightshopperPurchase> items)
    {
        if (currency == KnightshopperCurrency.Tomestone && AffordableTomestones(items) is { } affordable)
        {
            items = affordable;
        }

        var targets = KnightshopperTargets(items);
        return KnightshopperAction(
            Loc.Format(RelicsStrings.RunnerBuy, string.Join(", ", items.Select(item => item.Name)), KnightshopperIpc.CurrencyLabel(currency)),
            currency,
            () => targets,
            () => targets.All(target => GetOnCharacterItemCount(target.ItemId) >= target.Quantity));
    }

    private (string Step, int Slot, ComponentSource Source)? ExchangeStage(RelicLine line, ShoppingMaterialRow row)
    {
        if (row.Obtain != "fish")
        {
            return null;
        }

        foreach (var step in row.ForSteps)
        {
            for (var slot = 0; slot < line.JobList.Count; slot++)
            {
                if (ExchangeSourceFor(line, step, slot, [row.ItemId]) is var (_, source))
                {
                    return (step, slot, source);
                }
            }
        }

        return null;
    }

    private static bool CanFishFor(RelicLine line, (string Step, int Slot, ComponentSource Source) stage) =>
        MissingForTalk() is null && !GathersWithPreviousTool(line, stage.Step) && (stage.Source.RequiredQuest == 0 || IsQuestDone(stage.Source.RequiredQuest));

    private int LineShortCount(RelicLine line, Func<uint, uint> ownedLookup)
    {
        RefreshShoppingCache();
        if (!cachedLineShort.TryGetValue(line.CollectType, out var count))
        {
            cachedLineShort[line.CollectType] = count = MaterialsFor(line, ownedLookup).Count(row => row.Resolved && row.Short > 0);
        }

        return count;
    }

    private static string ShortText(ShoppingMaterialRow row) => $"{row.Short:N0} × {row.DisplayMaterial}";

    private Func<bool> HaveAll(IEnumerable<ShoppingMaterialRow> rows)
    {
        (uint ItemId, uint Target)[] targets = [.. rows.Select(row => (row.ItemId, row.OwnedInventory + row.Short)).Where(target => target.ItemId != 0)];
        return () => targets.All(target => CreateOwnedLookup()(target.ItemId) >= target.Target);
    }

    private void DrawMaterialRow(ShoppingMaterialRow row, bool showBuySource)
    {
        var source = data.MaterialSources.TryGetValue(row.ItemId, out var location)
            ? row.ObtainVia is not { } via || via == MaterialVia.MarketBoard
                ? DataText.Get("material_sources", location, row.ItemId.ToString())
                : Loc.Format(MaterialsStrings.LocationVia, DataText.Get("material_sources", location, row.ItemId.ToString()),
                    row.Obtain == "trade" ? row.ObtainLabel : MaterialObtain.Name(via))
            : row.ObtainLabel;
        if (showBuySource && row.BuyAlternative is { } currency)
        {
            source = VendorAlternativeUnlocked(row) ? Loc.Format(MaterialsStrings.NpcShopCurrency, MaterialObtain.Name(currency)) : Loc.Format(MaterialsStrings.NpcShopCurrencyQuestUnlockRequired, MaterialObtain.Name(currency));
        }

        var ready = row.Resolved && row.Short == 0;
        var state = row.Resolved ? ready ? MaterialsStrings.Ready : Loc.Format(MaterialsStrings.CountLeft, row.Short) : Loc.Format(MaterialsStrings.CountNeeded, row.Need);
        string?[] parts =
        [
            row.Resolved ? Loc.Format(RelicsStrings.NeedHave, row.Need, row.OwnedInventory) : MaterialsStrings.InventoryCouldNotBeMatchedForThisItem,
            source,
            row.OwnedQuestCredit > 0 ? Loc.Format(MaterialsStrings.CoveredByQuestRewards, row.OwnedQuestCredit) : null,
            showBuySource && row.Purchase is { Unit: > 0 } ? PurchaseSummary(row) : null,
            row.ForSteps.Count > 0 ? Loc.Format(MaterialsStrings.NeededForSteps, string.Join(", ", row.ForSteps.Select(GameText.Name))) : null,
        ];
        DrawItemRow(row.ItemId, row.DisplayMaterial, state, ready, string.Join(" · ", parts.Where(part => !string.IsNullOrWhiteSpace(part))));
    }

    private void DrawUnlockTasks(RelicLine line, IReadOnlyList<string> pendingUnlocks, IReadOnlyList<ShoppingMaterialRow> rows)
    {
        using var id = ImRaii.PushId("unlocks");
        using (Widgets.Card())
        {
            DrawGroupSummary(ShortCount(rows));
            DrawBuyActions(rows.Where(HasBuyOrTradeOption).ToArray(), line.CollectType,
                $"{GameText.Name(line.CollectType)}: {MaterialsStrings.OneTimeUnlocks}", "one-time unlocks");
            DrawGroupActions(MaterialGroup.Craft, rows.Where(row => row.Obtain == "craft" || row.Craftable).ToArray(), line, MaterialsStrings.OneTimeUnlocks);
            DrawGroupActions(MaterialGroup.Gather, rows.Where(row => row.Obtain is "gather" or "fish").ToArray(), line, MaterialsStrings.OneTimeUnlocks);
            Widgets.TextWrapped(MaterialsStrings.CompleteEachUnlockOnceToUpgradeAllJobs, MutedColor);
        }

        foreach (var step in pendingUnlocks)
        {
            using var stepId = ImRaii.PushId(step);
            using var card = Widgets.Card(GameText.Name(step));
            foreach (var instruction in UnlockInstructions(line.CollectType, step))
            {
                Widgets.TextWrapped(instruction, Theme.Colors.Text);
            }

            foreach (var row in rows.Where(row => row.ForSteps.Contains(step)).OrderBy(row => row.Resolved && row.Short == 0))
            {
                DrawMaterialRow(row, true);
            }
        }
    }

    private List<(string Step, int Tier, int JobsLeft)> StagesLeft(RelicLineStatus status, string query)
    {
        var line = status.Line;
        var ownership = GetOwnership();
        var skipped = LucisToolShortcut.SkippedSlots(line, ownership, config.LucisFirstJob);
        return
        [
            .. UnfinishedTiers(status)
                .Select(tier => (Step: line.StepName(tier), Tier: tier,
                    JobsLeft: Enumerable.Range(0, line.Jobs).Count(slot => !skipped.Contains(slot) && !ownership.IsStepDoneOrManual(line, slot, tier))))
                .Where(stage => stage.JobsLeft > 0 && (query.Length == 0 || Matches(stage.Step, query))),
        ];
    }

    private void DrawStagesLeft(RelicLine line, IReadOnlyList<(string Step, int Tier, int JobsLeft)> stages)
    {
        using var id = ImRaii.PushId("stages_left");
        using var card = Widgets.Card();
        foreach (var (step, tier, jobsLeft) in stages)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Loc.Format(MaterialsStrings.ActivityJobsLeft, GameText.Name(step), JobCount(jobsLeft)));
            NextButton(MaterialsStrings.OpenStage);
            if (ImGui.Button(MaterialsStrings.OpenStage + "##open_" + tier))
            {
                OpenTo(new RelicItemTarget(RelicTrackerDestinationTab.Relic, line.Expansion, line.CollectType));
                inspectedRelic = (line.CollectType, JobOf(config.DetailJob), CharacterScope.CurrentContentId);
                inspectedTier = tier;
            }
        }
    }

    private static bool IsBuyOrTrade(ShoppingMaterialRow row) => row.Obtain is "buy" or "trade";

    private static bool HasBuyOrTradeOption(ShoppingMaterialRow row) => IsBuyOrTrade(row) || row.BuyAlternative is not null;

    private IEnumerable<string> UnlockInstructions(string series, string step) =>
        ChecklistLine.Parse(catalog.StepChecklist(series, step)).Where(line => line.Kind == ChecklistKind.Once).Select(line => line.Text);

    private (ArmorCostRow Cost, string Currency, uint Inventory, uint Credit, uint Remaining)[] ArmorTierCosts(
        ArmorLine armor, ArmorSet set, ArmorTier tier, IEnumerable<ArmorCostRow> costs, Func<uint, uint> ownedLookup, RelicOwnership ownership, Dictionary<uint, uint> bags) =>
    [
        .. costs.Where(cost => cost.CollectType == tier.CollectType).Select(cost =>
        {
            uint credit = ArmorCostCalculator.ArmorPieceCredit(armor, set, tier, cost, ownedLookup, ownership);
            var (inventory, remaining) = ArmorCostCalculator.TakeFromBags(cost.CurrencyId, cost.AllTotal - Math.Min(credit, cost.AllTotal), bags, ownedLookup);
            return (cost, ItemDisplayNames.Resolve(cost.CurrencyId, cost.Currency), inventory, credit, remaining);
        }),
    ];

    private int ArmorShortCount(ArmorLine armor, Func<uint, uint> ownedLookup, RelicOwnership ownership)
    {
        RefreshShoppingCache();
        if (!cachedArmorShort.TryGetValue(armor.LineName, out var count))
        {
            Dictionary<uint, uint> bags = [];
            cachedArmorShort[armor.LineName] = count = data.ArmorCosts.TryGetValue(armor.Expansion, out var costs)
                ? armor.Sets.SelectMany(set => set.Tiers.SelectMany(tier => ArmorTierCosts(armor, set, tier, costs, ownedLookup, ownership, bags))).Count(row => row.Remaining > 0)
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
        Dictionary<uint, uint> bags = [];
        foreach (var set in armor.Sets)
        {
            bool drewSet = false;
            foreach (var tier in set.Tiers)
            {
                string tierName = $"{set.Name} {tier.Label}";
                var allCosts = ArmorTierCosts(armor, set, tier, costs, ownedLookup, ownership, bags);
                var tierCosts = allCosts
                    .Where(row => Matches(tierName, query) || Matches(row.Currency, query) || Matches(row.Cost.Currency, query) || Matches(row.Cost.CollectType, query))
                    .ToArray();
                var purchases = canShop && (Matches(tierName, query) || tierCosts.Length > 0)
                    ? GetPhantomArmorPurchases(armor, set, tier, ownership, ownedLookup, itemId => allCosts.FirstOrDefault(row => row.Cost.CurrencyId == itemId).Inventory)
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
                using var card = Widgets.Card();
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(HeaderColor, Loc.Format(MaterialsStrings.TierPieceCount, GameText.Name(tier.Label), have, tier.Pieces));
                if (purchases.Count > 0)
                {
                    DrawRunButton(MaterialsStrings.BuyAll, $"{GameText.Name(armor.LineName)}: {GameText.Name(set.Name)} {GameText.Name(tier.Label)}",
                        () => [BuyAction(KnightshopperCurrency.OccultCrescent, purchases)]);
                    DrawPhantomArmorShoppingButton(armor, set, tier, purchases);
                }

                foreach (var row in visibleCosts)
                {
                    string?[] parts =
                    [
                        ArmorCostPerPiece(row.Cost),
                        Loc.Format(MaterialsStrings.TotalCostInventoryCoveredByOwnedPieces, row.Cost.AllTotal, row.Inventory, row.Credit),
                        string.IsNullOrWhiteSpace(row.Cost.Note) ? null : DataText.Get("armor_notes", row.Cost.Note, row.Cost.CollectType, row.Cost.Currency),
                    ];
                    DrawItemRow(row.Cost.CurrencyId, row.Currency,
                        row.Remaining == 0 ? MaterialsStrings.Ready : Loc.Format(MaterialsStrings.CountLeft, row.Remaining), row.Remaining == 0,
                        string.Join(" · ", parts.Where(part => !string.IsNullOrWhiteSpace(part))));
                }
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
}
