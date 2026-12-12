using Lumina.Excel.Sheets;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private static readonly string[] ResplendentLists = ["Resplendent A", "Resplendent B", "Resplendent C"];

    // Gatherers and the fisher earn their tool with an achievement.
    private ResplendentSlot? ResplendentFor(RelicLine line, int slot) =>
        line.CollectType == ResplendentLine && catalog.Resplendent is { } chain && slot >= 0 && slot < chain.Slots.Count ? chain.Slots[slot] : null;

    private (List<StepAction> Actions, List<string> Manual) PlanResplendent(RelicLine line, string stepName, int slot, ResplendentSlot entry)
    {
        List<StepAction> actions = [];
        List<string> manual = [];
        var chain = catalog.Resplendent!;
        var final = ItemDisplayNames.Resolve(entry.Final, string.Empty);
        var make = Loc.Format(RelicsStrings.RunnerMakeComponents, $"{entry.Need:N0} × {final}");
        var missing = !KnightshopperIpc.IsReady ? "Knightshopper"
            : !ArtisanIpc.TryGetRelicToolListId(ResplendentLists[0], slot, out _) ? "Artisan"
            : !MappingTheRealmIpc.IsReady ? "MappingTheRealm"
            : !TextAdvanceIpc.IsEnabled ? "TextAdvance"
            : null;
        if (missing is not null)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, make, missing));
            return (actions, manual);
        }

        ComponentChain.Tier[] Tiers() => [.. entry.Tiers.Select(tier =>
            new ComponentChain.Tier(GetOnCharacterItemCount(tier.Material), CollectableCount(tier.Component, tier.MinCollectability), tier.PerCraft))];
        uint Finals() => GetOnCharacterItemCount(entry.Final);

        // Scrips are only spent once the crafts can run.
        var job = CraftJob(line, slot);
        if (CraftRecipes(entry.Tiers[0].Component).FirstOrDefault(recipe => recipe.Job == job) is not { } first)
        {
            return (actions, manual);
        }

        if (JobLevel(job) < first.Level)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerLevelForComponents, GameText.Job(line.JobList[slot]), first.Level));
            return (actions, manual);
        }

        if (MissingRecipeBook(first.RecipeId) is { } book)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerLearnRecipeBook, book));
            return (actions, manual);
        }

        var crafts = ComponentChain.CraftsLeft(Tiers(), Finals(), entry.Need, entry.BestReward);
        manual.AddRange(MissingForCraft(CraftMaterials(entry.Tiers.Select((tier, index) => (tier.Component, (int)crafts[index])), job,
                itemId => entry.Tiers.Any(tier => tier.Material == itemId) ? int.MaxValue / 2 : 0))
            .Select(what => Loc.Format(RelicsStrings.RunnerManualGet, what)));
        if (manual.Count > 0)
        {
            return (actions, manual);
        }

        if (catalog.QuestsFor(line.CollectType, stepName)?.ForSlot(slot) is { } quests
            && !PlanPrerequisites(quests, [], new HashSet<uint>(), actions, actions, manual))
        {
            return (actions, manual);
        }

        ProgressLoop? loop = null;
        var rounds = 0;
        var bought = 0u;
        actions.Add(new(
            make,
            () =>
            {
                rounds = 0;
                bought = 0;
                // Every action checks its own gain, so a round that finishes is progress.
                loop = new(() => Environment.TickCount64, () => Finals() >= entry.Need, () => rounds, PlanRound);
                return null;
            },
            () =>
            {
                loop?.Update();
                return loop is { Finished: false };
            },
            () => Finals() >= entry.Need,
            () => loop?.Abort(),
            null,
            () => LoopOutcome(loop),
            () => $"{loop?.CurrentLabel} ({Finals():N0} / {entry.Need:N0} × {final})"));
        actions.Add(TradeAction(new(chain.Npc, chain.Territory, []), new(chain.ToolShop, line.RelicId(slot, 0)), () =>
        {
            InvalidateOwnershipCache();
            return GetOwnership().IsStepDoneOrManual(line, slot, 0);
        }));
        return (actions, manual);

        (List<StepAction> Actions, List<string> Manual) PlanRound()
        {
            rounds++;
            var (step, tier, amount) = ComponentChain.Next(Tiers(), Finals(), entry.Need, entry.BestReward);
            if (step == ChainStep.Buy && (bought += amount) > ComponentChain.MostNeeded(Tiers(), entry.Need))
            {
                return ([], [RelicsStrings.ComponentsTooPoor]);
            }

            return ([step switch
            {
                ChainStep.HandIn => HandInAction(chain.Npc, chain.Territory, chain.Shop, slot,
                    [.. entry.Tiers.Select(source => new Runner.Collectables.HandInSource(source.Component, () => CollectableCount(source.Component, source.MinCollectability)))],
                    () => Tiers().All(held => held.Components == 0)),
                ChainStep.Craft => WithCraftPrep(CraftComponents(tier, amount), () => [(entry.Tiers[tier].Component, (int)amount)], job),
                _ => BuyMaterial(entry.Tiers[0].Material, amount),
            }], []);
        }

        StepAction CraftComponents(int tier, uint amount)
        {
            var list = ArtisanListAction(Loc.Format(RelicsStrings.RunnerCraft, ItemDisplayNames.Resolve(entry.Tiers[tier].Component, string.Empty)), ResplendentLists[tier], slot);
            return list with
            {
                IsDone = () => list.IsDone() && !ComponentChain.BatchFailed(amount, Tiers()[tier].Components),
                WhyUnfinished = () => list.WhyUnfinished?.Invoke() ?? RelicsStrings.ComponentsTooPoor,
            };
        }
    }

    private static StepAction BuyMaterial(uint material, uint amount)
    {
        var target = GetOnCharacterItemCount(material) + amount;
        return KnightshopperAction(
            Loc.Format(RelicsStrings.RunnerBuy, $"{amount:N0} × {ItemDisplayNames.Resolve(material, string.Empty)}", KnightshopperIpc.CurrencyLabel(KnightshopperCurrency.Scrip)),
            KnightshopperCurrency.Scrip,
            () => [(material, target)],
            () => GetOnCharacterItemCount(material) >= target);
    }

    private static string? MissingRecipeBook(uint recipe) =>
        Svc.Data.GetExcelSheet<Recipe>().GetRowOrDefault(recipe)?.SecretRecipeBook.ValueNullable is { RowId: > 0 } book && !Svc.UnlockState.IsSecretRecipeBookUnlocked(book)
            ? ItemDisplayNames.Resolve(book.Item.RowId, book.Name.ToString())
            : null;
}
