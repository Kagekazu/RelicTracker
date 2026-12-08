using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Materials;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private void DrawMaterialsPlan(string expansionId)
    {
        if (DrawCatalogLoadError())
        {
            return;
        }

        string? scope = string.IsNullOrEmpty(config.TrackerLineFilter) ? null : config.TrackerLineFilter;
        string query = materialFilter.Trim();
        using var pane = ImRaii.Child($"##MaterialsPlan_{expansionId}_{scope}", new(0, -1), false);
        if (!pane)
        {
            return;
        }

        bool buying = DrawKnightshopperStatus();
        var statuses = TrackerStatuses(expansionId, scope);
        Func<uint, uint> ownedLookup = CreateOwnedLookup();
        DrawLucisFirstJobPicker(expansionId, scope);
        if (statuses.Count > 0)
        {
            var title = scope is not null ? GameText.Name(scope) : (statuses.Count == 1
                ? GameText.Name(statuses[0].Line.CollectType)
                : ExpansionNames.IsTools(expansionId) ? MaterialsStrings.RelicTools : MaterialsStrings.RelicWeapons);
            DrawWeaponAndToolPlan(expansionId, scope, title, statuses, ownedLookup, query, buying);
        }

        foreach (var armor in catalog.ArmorLinesFor(expansionId).Where(line => scope is null || line.LineName == scope))
        {
            if (statuses.Count > 0)
            {
                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();
            }

            DrawArmorPlan(armor, ownedLookup, query, buying);
        }
    }

    private void DrawWeaponAndToolPlan(
        string expansionId,
        string? scope,
        string title,
        IReadOnlyList<RelicLineStatus> statuses,
        Func<uint, uint> ownedLookup,
        string query,
        bool buying)
    {
        ImGui.TextColored(HeaderColor, title);
        var materials = MergeByMaterial(GetTrackerShoppingMaterials(expansionId, scope, ownedLookup));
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
        var activities = GetActivities(expansionId, statuses);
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

        if (perWeapon.Length == 0 && pendingUnlocks.Length == 0 && activities.Count == 0 && rewards.Length == 0)
        {
            ImGui.TextUnformatted(query.Length == 0 ? MaterialsStrings.NoMaterialsOrQuestsLeftToShow : MaterialsStrings.NoMatchingMaterialsOrQuests);
            return;
        }

        if (!ImGui.BeginTabBar("##MaterialTasks"))
        {
            return;
        }

        try
        {
            if (buy.Length > 0 && ImGui.BeginTabItem(MaterialsStrings.BuyAndTrade + "###Buy"))
            {
                if (!buying)
                {
                    DrawKnightshopperBar(buy, query.Length == 0 ? null : "search results");
                }
                DrawMaterialTasks(buy, showBuySource: true);
                ImGui.EndTabItem();
            }
            if (craft.Length > 0 && ImGui.BeginTabItem(MaterialsStrings.Craft + "##craft_tab"))
            {
                if (ExpansionNames.IsTools(expansionId) && ArtisanIpc.SupportsRelicToolLists)
                {
                    ImGui.TextWrapped(MaterialsStrings.ChooseCrafterForToolArtisanList);
                }
                else
                {
                    DrawArtisanWeaponListButtons(expansionId, craft);
                }
                DrawMaterialTasks(craft);
                ImGui.EndTabItem();
            }
            if (gather.Length > 0 && ImGui.BeginTabItem(MaterialsStrings.GatherAndFish + "##gather_fish_tab"))
            {
                DrawGatherChillButton(gather);
                DrawMaterialTasks(gather);
                ImGui.EndTabItem();
            }
            if ((content.Length > 0 || activities.Count > 0 || rewards.Length > 0) && ImGui.BeginTabItem(MaterialsStrings.QuestsAndDuties + "##quests_duties_tab"))
            {
                if (rewards.Length > 0)
                {
                    DrawQuestRewardsSubsection($"{expansionId}|PlanRewards", rewards);
                }
                DrawMaterialTasks(content);
                foreach (var activity in activities)
                {
                    using var id = ImRaii.PushId(activity.Line);
                    using var detail = ImRaii.TreeNode(Loc.Format(MaterialsStrings.ActivityJobsLeft, GameText.Name(activity.Step), Plural(activity.JobsLeft, "job")) + $"###{activity.Step}");
                    if (detail)
                    {
                        DrawMaterialActivityChecklist(activity);
                        if (!string.IsNullOrWhiteSpace(activity.Note) && ImGui.CollapsingHeader(MaterialsStrings.QuestDetails + "##quest_details"))
                        {
                            DrawNote(activity.Note);
                        }
                    }
                }
                ImGui.EndTabItem();
            }
            if (pendingUnlocks.Length > 0 && ImGui.BeginTabItem(MaterialsStrings.OneTimeUnlocks + "##one_time_unlocks"))
            {
                DrawUnlockTasks(expansionId, pendingUnlocks, unlocks, buying, query.Length > 0);
                ImGui.EndTabItem();
            }
        }
        finally
        {
            ImGui.EndTabBar();
        }
    }

    private void DrawMaterialActivityChecklist(TrackerActivity activity)
    {
        var note = catalog.StepChecklist(activity.Line, activity.Step);
        if (note is not null && note.Contains("[[", StringComparison.Ordinal))
        {
            // Materials covers every class. Let players inspect the variant they need.
            foreach (var (label, slot) in new[] { (MaterialsStrings.Crafters, 0), (MaterialsStrings.MinerAndBotanist, 8), (MaterialsStrings.Fisher, 10) })
            {
                using var role = ImRaii.TreeNode(label + "##" + slot);
                if (role)
                {
                    DrawRelicChecklist(ChecklistLines(NoteForDiscipline(note, slot)));
                }
            }
        }
        else
        {
            DrawRelicChecklist(ChecklistLines(note));
        }
    }

    private void DrawUnlockTasks(
        string expansionId,
        IReadOnlyList<(string Series, string Step)> pendingUnlocks,
        IReadOnlyList<ShoppingMaterialRow> rows,
        bool buying,
        bool filtered)
    {
        ImGui.TextWrapped(MaterialsStrings.CompleteEachUnlockOnceToUpgradeAllJobs);
        var purchases = rows.Where(row => row.Obtain == "buy" || row.BuyAlternative is not null).ToArray();
        if (!buying && purchases.Length > 0)
        {
            DrawKnightshopperBar(purchases, filtered ? "one-time unlocks - search results" : "one-time unlocks");
        }

        foreach (var (series, step) in pendingUnlocks)
        {
            using var id = ImRaii.PushId($"{series}/{step}");
            if (!ImGui.CollapsingHeader(step, ImGuiTreeNodeFlags.DefaultOpen))
            {
                continue;
            }

            foreach (var instruction in UnlockInstructions(series, step))
            {
                ImGui.TextWrapped(instruction);
            }

            var stepRows = rows.Where(row => row.ForSteps.Contains(step)).ToArray();
            var buy = stepRows.Where(HasBuyOrTradeOption).ToArray();
            if (buy.Length > 0)
            {
                ImGui.TextColored(HeaderColor, MaterialsStrings.BuyAndTrade);
                DrawMaterialTasks(buy, showBuySource: true);
            }

            var craft = stepRows.Where(row => row.Obtain == "craft" || row.Craftable).ToArray();
            if (craft.Length > 0)
            {
                ImGui.TextColored(HeaderColor, MaterialsStrings.Craft);
                DrawArtisanWeaponListButtons(expansionId, craft);
                DrawMaterialTasks(craft);
            }

            var gather = stepRows.Where(row => row.Obtain is "gather" or "fish").ToArray();
            if (gather.Length > 0)
            {
                ImGui.TextColored(HeaderColor, MaterialsStrings.GatherAndFish);
                DrawGatherChillButton(gather);
                DrawMaterialTasks(gather);
            }

            var content = stepRows.Where(row => !IsBuyOrTrade(row) && row.Obtain is not ("craft" or "gather" or "fish")).ToArray();
            if (content.Length > 0)
            {
                ImGui.TextColored(HeaderColor, MaterialsStrings.CollectFromContent);
                DrawMaterialTasks(content);
            }
        }
    }

    private static bool IsBuyOrTrade(ShoppingMaterialRow row) => row.Obtain is "buy" or "trade";

    private static bool HasBuyOrTradeOption(ShoppingMaterialRow row) => IsBuyOrTrade(row) || row.BuyAlternative is not null;

    private IEnumerable<string> UnlockInstructions(string series, string step) =>
        ChecklistLines(catalog.StepChecklist(series, step))
            .Where(line => line.StartsWith("Once: ", StringComparison.Ordinal))
            .Select(line => Sentence(line[6..]));

    private void DrawMaterialTasks(IEnumerable<ShoppingMaterialRow> rows, bool showBuySource = false)
    {
        foreach (var row in rows.OrderBy(row => row.Resolved && row.Short == 0))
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
            var state = row.Resolved ? row.Short == 0 ? MaterialsStrings.Ready : Loc.Format(MaterialsStrings.CountLeft, row.Short) : Loc.Format(MaterialsStrings.CountNeeded, row.Need);
            using var id = ImRaii.PushId(row.Material);
            using var detail = DrawMaterialTask(PrimaryItemId(row), row.DisplayMaterial, state, source, row.Resolved && row.Short == 0);
            if (!detail)
            {
                continue;
            }

            ImGui.TextWrapped(row.Resolved
                ? Loc.Format(MaterialsStrings.TotalNeededInInventory, row.Need, row.OwnedInventory)
                : MaterialsStrings.InventoryCouldNotBeMatchedForThisItem);
            if (!showBuySource && row.Resolved && row.Obtain is "gather" or "fish" && GatherChillIpc.IsReady)
            {
                DrawGatherChillRowButton(row);
            }
            if (row.OwnedQuestCredit > 0)
            {
                ImGui.TextUnformatted(Loc.Format(MaterialsStrings.CoveredByQuestRewards, row.OwnedQuestCredit));
            }
            if (row.ForSteps.Count > 0)
            {
                ImGui.TextWrapped(Loc.Format(MaterialsStrings.NeededForSteps, string.Join(", ", row.ForSteps.Select(GameText.Name))));
            }
            if (row.Purchase is { Unit: > 0 } && PurchaseSummary(row) is { } purchase)
            {
                ImGui.TextWrapped(purchase);
            }
        }
    }

    private void DrawArmorPlan(ArmorLine armor, Func<uint, uint> ownedLookup, string query, bool buying)
    {
        ImGui.TextColored(HeaderColor, GameText.Name(armor.LineName));
        if (!data.ArmorCosts.TryGetValue(armor.Expansion, out var costs))
        {
            ImGui.TextUnformatted(MaterialsStrings.NoArmorCostsAreAvailable);
            return;
        }

        var ownership = GetOwnership();
        using var armourScope = ImRaii.PushId(armor.LineName);
        bool canShop = !buying && KnightshopperIpc.IsReady && armor.Expansion == "DT" && armor.LineName == "Phantom Armor";

        bool any = false;
        foreach (var set in armor.Sets)
        {
            bool drewSet = false;
            foreach (var tier in set.Tiers)
            {
                string tierName = $"{set.Name} {tier.Label}";
                var tierCosts = costs.Where(cost => cost.CollectType == tier.CollectType)
                    .Select(cost =>
                    {
                        uint inventory = ownedLookup(cost.CurrencyId);
                        uint credit = ArmorCostCalculator.ArmorPieceCredit(armor, set, tier, cost, ownedLookup, ownership);
                        uint owned = inventory + credit;
                        return (Cost: cost, Currency: ItemDisplayNames.Resolve(cost.CurrencyId, cost.Currency),
                            Inventory: inventory, Credit: credit, Remaining: cost.AllTotal > owned ? cost.AllTotal - owned : 0);
                    })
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
                ImGui.TextUnformatted(Loc.Format(MaterialsStrings.TierPieceCount, GameText.Name(tier.Label), have, tier.Pieces));
                using var tierId = ImRaii.PushId(tier.CollectType);
                if (purchases.Count > 0)
                {
                    ImGui.SameLine();
                    DrawPhantomArmorShoppingButton(set, tier, purchases);
                }
                foreach (var row in visibleCosts)
                {
                    var state = row.Remaining == 0 ? MaterialsStrings.Ready : Loc.Format(MaterialsStrings.CountLeft, row.Remaining);
                    using var id = ImRaii.PushId(row.Cost.Currency);
                    using var detail = DrawMaterialTask(row.Cost.CurrencyId, row.Currency, state, ArmorCostPerPiece(row.Cost),
                        row.Remaining == 0);
                    if (!detail)
                    {
                        continue;
                    }

                    ImGui.TextWrapped(Loc.Format(MaterialsStrings.TotalCostInventoryCoveredByOwnedPieces, row.Cost.AllTotal, row.Inventory, row.Credit));
                    ImGui.TextWrapped(MaterialsStrings.EachTierCountsCurrencyInBags);
                    if (!string.IsNullOrWhiteSpace(row.Cost.Note))
                    {
                        ImGui.TextWrapped(DataText.Get("armor_notes", row.Cost.Note, row.Cost.CollectType, row.Cost.Currency));
                    }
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
