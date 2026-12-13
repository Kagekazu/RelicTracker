using ECommons.ExcelServices;
using Lumina.Excel.Sheets;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Crafting;

namespace RelicTracker;

public sealed partial class PluginUI
{
    // From Questionable (Kagekazu fork), Data/ShopData.cs.
    private static readonly Lazy<ILookup<uint, uint[]>> GilShopQuests = new(() =>
    {
        var shops = Svc.Data.GetExcelSheet<GilShop>();
        return Svc.Data.GetSubrowExcelSheet<GilShopItem>()
            .SelectMany(rows => rows)
            .Where(row => row.Item.RowId != 0)
            .ToLookup(row => row.Item.RowId, row => row.QuestRequired.Select(quest => quest.RowId)
                .Append(shops.GetRowOrDefault(row.RowId)?.Quest.RowId ?? 0)
                .Where(quest => quest != 0)
                .ToArray());
    });

    private static bool SoldForGil(uint itemId) => GilShopQuests.Value[itemId].Any(quests => quests.All(quest => IsQuestDone(quest)));

    // From Questionable (Kagekazu fork), Controller/Steps/Shared/Craft.cs.
    private static IReadOnlyList<CraftPlan.Recipe> CraftRecipes(uint itemId) =>
        Svc.Data.GetExcelSheet<RecipeLookup>().GetRowOrDefault(itemId) is not { } lookup
            ? []
            : [.. new[] { lookup.CRP, lookup.BSM, lookup.ARM, lookup.GSM, lookup.LTW, lookup.WVR, lookup.ALC, lookup.CUL }
                .Where(recipe => recipe.RowId != 0)
                .Select(recipe => recipe.ValueNullable)
                .OfType<Recipe>()
                .Select(recipe => new CraftPlan.Recipe(recipe.RowId, (Job)(recipe.CraftType.RowId + (uint)Job.CRP), recipe.RecipeLevelTable.Value.ClassJobLevel,
                    recipe.AmountResult, [.. Enumerable.Range(0, recipe.Ingredient.Count).Select(index => (recipe.Ingredient[index].RowId, (int)recipe.AmountIngredient[index]))]))];

    private static Job JobOf(string? abbreviation) => Enum.TryParse<Job>(abbreviation, true, out var job) ? job : default;

    private static int JobLevel(Job job) =>
        Svc.Data.GetExcelSheet<ClassJob>().GetRowOrDefault((uint)job) is { } classJob ? Svc.PlayerState.GetClassJobLevel(classJob) : 0;

    private static Job CraftJob(RelicLine line, int slot) =>
        ExpansionNames.IsTools(line.Expansion) && slot is >= 0 and <= 7 ? (Job)((uint)Job.CRP + (uint)slot) : (Job)Svc.PlayerState.ClassJob.RowId;

    // `coming` is what the stage's own buy, gather and restock actions still bring in.
    private static List<CraftPlan.Material> CraftMaterials(IEnumerable<(uint ItemId, int Missing)> targets, Job preferred, Func<uint, int>? coming = null)
    {
        (uint ItemId, int Missing)[] craftable = [.. targets.Where(target => target.Missing > 0 && CraftRecipes(target.ItemId).Count > 0)];
        if (craftable.Length == 0)
        {
            return [];
        }

        Dictionary<uint, int> retainers = [];
        return CraftPlan.Make(craftable, preferred, new(
            itemId => (int)GetOnCharacterItemCount(itemId) + (coming?.Invoke(itemId) ?? 0),
            CraftRecipes,
            JobLevel,
            itemId => retainers.TryGetValue(itemId, out var held) ? held : retainers[itemId] = !MappingTheRealmIpc.IsReady ? 0
                : (int)MogVaultIpc.Locations(CharacterScope.CurrentContentId, [itemId]).Where(IsTakeable).Sum(entry => entry.Quantity),
            itemId => KnightshopperIpc.IsReady && SoldForGil(itemId),
            itemId => GatherChillIpc.IsReady && GatherChillIpc.CanGather(itemId))).Materials;
    }

    private static List<string> MissingForCraft(IEnumerable<CraftPlan.Material> materials) =>
        [.. materials.Where(material => material.Source == CraftPlan.ESource.Missing).Select(MaterialText)];

    private static string MaterialText(CraftPlan.Material material) => $"{material.Amount:N0} × {ItemDisplayNames.Resolve(material.ItemId, string.Empty)}";

    private IEnumerable<(uint ItemId, int Missing)> CraftTargets(RelicLine line, string stepName, int slot) =>
        GetStepItems(line, stepName, slot).Where(item => item.Obtain == "craft" && item.Depth == 0 && item.ItemId != 0)
            .Select(item => (item.ItemId, (int)Math.Max(item.Need, item.Owned) - (int)item.Owned));

    // One run of a weapon stage's list makes one set across all classes.
    private IEnumerable<(uint ItemId, int Missing)> CraftSet(RelicLine line, string stepName) =>
        data.Expansions.TryGetValue(line.Expansion, out var sheet)
            ? sheet.Materials
                .Where(row => row.Obtain == "craft" && string.IsNullOrWhiteSpace(row.CraftOf) && row.MaterialIds.Count > 0
                    && string.Equals(row.Step?.Trim(), stepName, StringComparison.OrdinalIgnoreCase))
                .Select(row => (row.MaterialIds[0], (int)row.PerUnitCount - (int)BagCount(row.MaterialIds[0], row.Hq)))
            : [];

    // Artisan's list decides how much it makes, so the action is done once the list has run.
    private static StepAction ArtisanListAction(string label, string step, int craftSlot)
    {
        var started = false;
        return new(
            label,
            () =>
            {
                started = ArtisanIpc.TryStartRelicToolList(step, craftSlot, out var error);
                return started ? null : error ?? RelicsStrings.ArtisanDidntStartTheList;
            },
            ArtisanIpc.IsCrafting,
            () => started && !ArtisanIpc.IsListHalted(),
            () => { },
            null,
            () => ArtisanIpc.IsListHalted() ? Resources.Integrations.IntegrationsStrings.ArtisanPausedTheList : null);
    }

    // Artisan's list skips what it has no materials for, so they are brought in first.
    private static StepAction WithCraftPrep(StepAction list, Func<IEnumerable<(uint ItemId, int Missing)>> targets, Job preferred)
    {
        var runner = new StepRunner(() => Environment.TickCount64);
        return list with
        {
            Start = () =>
            {
                var materials = CraftMaterials(targets(), preferred);
                var missing = MissingForCraft(materials);
                if (missing.Count > 0)
                {
                    return Loc.Format(RelicsStrings.CraftNeedsFirst, string.Join(", ", missing));
                }

                List<StepAction> actions = [];
                var held = materials.Where(material => material.Source == CraftPlan.ESource.Retainers).ToList();
                if (held.Count > 0)
                {
                    actions.Add(RestockAction([.. held.Select(MaterialText)], () => [.. held.Select(material => new Runner.Retainers.RetainerRequest(material.ItemId, false, (uint)material.Total))]));
                }

                var sold = materials.Where(material => material.Source == CraftPlan.ESource.Vendor).ToList();
                if (sold.Count > 0)
                {
                    actions.Add(KnightshopperAction(
                        Loc.Format(RelicsStrings.RunnerBuy, string.Join(", ", sold.Select(MaterialText)), KnightshopperIpc.CurrencyLabel(KnightshopperCurrency.Gil)),
                        KnightshopperCurrency.Gil,
                        () => [.. sold.Select(material => (material.ItemId, (uint)material.Total))],
                        () => sold.All(material => GetOnCharacterItemCount(material.ItemId) >= material.Total)));
                }

                foreach (var material in materials.Where(material => material.Source == CraftPlan.ESource.Gathering))
                {
                    actions.Add(new(
                        Loc.Format(RelicsStrings.RunnerGather, MaterialText(material)),
                        () => GatherChillIpc.TryStartJob(material.ItemId, (uint)material.Amount, out var error) ? null : error,
                        GatherChillIpc.IsOwnJobActive,
                        () => GetOnCharacterItemCount(material.ItemId) >= material.Total,
                        GatherChillIpc.CancelOwnJob,
                        null,
                        GatherChillIpc.JobFailure));
                }

                actions.Add(list);
                runner.Start("craft", actions, []);
                return null;
            },
            IsBusy = () =>
            {
                runner.Update();
                return runner.IsRunning;
            },
            Cancel = runner.Stop,
            WhyUnfinished = () => runner.FailedAction is { } failed && failed != list.Label
                ? runner.Error is { } error ? $"{failed}: {error}" : failed
                : runner.Error ?? list.WhyUnfinished?.Invoke(),
            DrivesItself = true,
        };
    }
}
