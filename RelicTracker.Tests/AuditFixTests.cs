using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using RelicTracker.Framework;
using Xunit;

namespace RelicTracker.Tests;

public class AuditFixTests
{
    private static readonly string[] ToolJobs = ["CRP", "BSM", "ARM", "GSM", "LTW", "WVR", "ALC", "CUL", "MIN", "BTN", "FSH"];

    [Fact]
    public void AtmaCountsEachDifferentItemOnlyUpToItsShare()
    {
        var line = WeaponLine();
        var atmaIds = Enumerable.Range(100, 12).Select(id => (uint)id).ToList();
        var sheet = Sheet("ARR", new ExpansionMaterialRow
        {
            Step = "Relic", Material = "Atma", MaterialIds = atmaIds, PerUnit = 12, Jobs = [true, true], Obtain = "content",
        });

        // 24 of one Atma covers only that Atma's share (2 jobs need 1 each), not the whole 24.
        var row = Assert.Single(Build("ARR", sheet, line, id => id == 100 ? 24u : 0u));
        Assert.Equal(24u, row.Need);
        Assert.Equal(2u, row.OwnedInventory);
        Assert.Equal(22u, row.Short);
    }

    [Fact]
    public void CraftedTurnInRemovesItsIngredientsFromTheList()
    {
        var line = ToolLine();
        var sheet = Sheet("DoHDoL",
            ToolRow("Rivets", 20, role: "craft"),
            ToolRow("Iron Sand", 20, craftOf: "Rivets", role: "scrip"),
            ToolRow("Manasilver", 20, craftOf: "Rivets"));

        var none = Build("DoHDoL", sheet, line, _ => 0u);
        Assert.Equal(new uint[] { 20, 20, 20 }, none.Select(row => row.Need));

        var half = Build("DoHDoL", sheet, line, _ => 10u);
        Assert.Equal(10u, half.Single(row => row.Material == "Iron Sand").Need);

        var all = Build("DoHDoL", sheet, line, _ => 20u);
        Assert.Equal(["Rivets"], all.Select(row => row.Material));
    }

    [Fact]
    public void QuestRewardCreditIsCappedAtTheJobsStillNeedingIt()
    {
        var sheet = Sheet("DoHDoL",
            new ExpansionMaterialRow { Step = "Supra", Material = "Seal", Role = "quest", MaterialIds = [900], PerUnit = 1, Jobs = [] },
            new ExpansionMaterialRow { Step = "Supra", Material = "Rock", Role = "covers", CraftOf = "Seal", PerUnit = 5, Jobs = [] });
        var index = ShoppingListBuilder.BuildQuestRewardIndex(sheet);

        Assert.Equal(10u, ShoppingListBuilder.QuestCreditFor("Supra", "Rock", 2, index, id => id == 900 ? 3u : 0u));
        Assert.Equal(0u, ShoppingListBuilder.QuestCreditFor("Supra", "Rock", 0, index, id => id == 900 ? 3u : 0u));
    }

    [Fact]
    public void AnotherJobsSealGivesNoCredit()
    {
        ExpansionMaterialRow Row(string material, string role, int job, string? craftOf = null, uint id = 0) => new()
        {
            Step = "Supra", Material = material, Role = role, CraftOf = craftOf, PerUnit = 2, MaterialIds = id == 0 ? [] : [id],
            Jobs = [.. Enumerable.Range(0, 11).Select(slot => (bool?)(slot == job))],
        };
        var index = ShoppingListBuilder.BuildQuestRewardIndex(Sheet("DoHDoL", Row("Mining Seal", "quest", 8, id: 900), Row("Demimateria", "covers", 8, "Mining Seal")));

        Assert.Equal(2u, ShoppingListBuilder.QuestCreditFor("Supra", "Demimateria", 1, index, id => id == 900 ? 1u : 0u, toolSlot: 8));
        Assert.Equal(0u, ShoppingListBuilder.QuestCreditFor("Supra", "Demimateria", 1, index, id => id == 900 ? 1u : 0u, toolSlot: 9));
    }

    [Fact]
    public void HighQualityPartsOnlyCountTheirHighQualityCopies()
    {
        var sheet = Sheet("DoHDoL", new ExpansionMaterialRow { Material = "Petrified Orb", MaterialIds = [10100], Hq = true });
        var owned = ShoppingListBuilder.HqAware(sheet, id => id switch { 10100 => 5u, 10100 + ShoppingListBuilder.HqItemOffset => 2u, 10124 => 7u, _ => 0u });

        Assert.Equal(2u, owned(10100));
        Assert.Equal(7u, owned(10124));
    }

    [Fact]
    public void ArmorCostsComeFromShopPricesPerSlot()
    {
        var line = new ArmorLine
        {
            Sets =
            [
                new()
                {
                    Tiers =
                    [
                        new() { CollectType = "Bozjan Armor", Pieces = 35, PieceIds = [1, 2, 3, 4, 5] },
                        new() { CollectType = "Augmented Law's Order", Pieces = 35, PieceIds = [11, 12, 13, 14, 15] },
                    ],
                },
            ],
        };
        IEnumerable<(uint, string, uint)> Prices(uint id) => id switch
        {
            <= 5 => [(100, "Coin", id is 2 or 4 ? 28u : 14u)],
            <= 15 => [(id + 10, "Token", 1)],
            _ => [(id + 10, "Plating", 10)],
        };

        var costs = ArmorShopResolver.BuildCosts(line, Prices, new() { ["Bozjan Armor"] = new() { ["Coin"] = "Note" } });

        Assert.Equal(new uint[] { 14, 28, 14, 28, 14 }, costs[0].SlotPrices);
        Assert.Equal((686u, "Note"), (costs[0].AllTotal, costs[0].Note));
        Assert.Equal(6, costs.Count);
        Assert.All(costs.Skip(1), cost => Assert.Equal(("Plating", 70u), (cost.Currency, cost.AllTotal)));
    }

    [Fact]
    public void FinishedUnlockQuestDropsItsMaterials()
    {
        var line = WeaponLine();
        var sheet = Sheet("ARR", new ExpansionMaterialRow
        {
            Step = "Relic", Material = "Axle", MaterialIds = [0], PerUnit = 30, Jobs = [true, true], OneTime = true, UnlockQuest = 7,
        });

        Assert.Equal(30u, Assert.Single(Build("ARR", sheet, line, _ => 0u, quest => quest == 8)).Need);
        Assert.Empty(Build("ARR", sheet, line, _ => 0u, quest => quest == 7));
    }

    [Fact]
    public void AchievementCompletesItsStepAndEarlierOnes()
    {
        var catalog = new RelicCatalog();
        Set(catalog, nameof(RelicCatalog.Lines), new List<RelicLine>
        {
            new() { CollectType = "Test Weapons", Jobs = 2, TierCount = 3, JobList = ["PLD", "WAR"], AchievementIds = [0, 0, 50, 51, 0, 0] },
        });

        Assert.Equal(
            new[] { "Test Weapons|WAR|0", "Test Weapons|WAR|1" },
            RelicStatusService.BuildAchievementStepKeys(catalog, id => id == 51).Order());
    }

    [Fact]
    public void OwningPhantomVisionCompletesTheArcanautsPieceAndItsCost()
    {
        var catalog = Catalog();
        var line = catalog.ArmorLines.Single(armor => armor.Expansion == "DT");
        var vision = line.Sets.Single(set => set.Name == ArmorCostCalculator.PhantomVisionSet);
        uint ownedId = vision.Tiers[3].PieceIds[7];
        Func<uint, uint> lookup = id => id == ownedId ? 1u : 0u;

        var done = RelicStatusService.BuildArmorPieceDoneKeys(catalog, lookup);
        Assert.Contains("Phantom Vision|7", done);
        Assert.Contains("Phantom Vision +3|7", done);
        Assert.All(line.Sets.Single(set => set.Name == ArmorCostCalculator.ArcanautsSet).Tiers,
            tier => Assert.Contains($"{tier.CollectType}|7", done));
        Assert.DoesNotContain("Phantom Vision|8", done);

        var fixative = new ArmorCostRow { CollectType = "Arcanaut's Armor +2", CurrencyId = 1, Currency = "X-Fixative", Sets = 7 };
        Array.Fill(fixative.SlotPrices, 6u);
        var arcanauts = line.Sets.Single(set => set.Name == ArmorCostCalculator.ArcanautsSet);
        Assert.Equal(6u, ArmorCostCalculator.ArmorPieceCredit(line, arcanauts, arcanauts.Tiers[2], fixative, lookup));
    }

    [Fact]
    public void ArmorPieceCountsCombineEverySource()
    {
        var snapshot = new FfxivCollectSnapshot { Owned = [new() { Order = 3, Type = new() { Name = "Phantom Vision" } }] };
        var ownership = new RelicOwnership(
            snapshot,
            manualArmor: new HashSet<string>(["Phantom Vision|0"], StringComparer.Ordinal),
            inventoryArmor: new HashSet<string>(["Phantom Vision|1"], StringComparer.Ordinal));

        Assert.True(ownership.IsArmorPieceOwned("Phantom Vision", 2));
        Assert.Equal(3, ownership.OwnedPieceCount("Phantom Vision", 35));
    }

    [Fact]
    public void ALaterTierOnFfxivCollectCompletesEarlierTiers()
    {
        var line = new RelicLine { CollectType = "Test Weapons", Jobs = 2, TierCount = 3, JobList = ["PLD", "WAR"] };
        // Order = tier * jobs + slot + 1, so WAR (slot 1) at tier 2 is order 6.
        var ownership = new RelicOwnership(new FfxivCollectSnapshot { Owned = [new() { Order = 6, Type = new() { Name = "Test Weapons" } }] });

        Assert.True(ownership.IsCollectStepDone(line, 1, 0));
        Assert.True(ownership.IsCollectStepDone(line, 1, 2));
        Assert.False(ownership.IsCollectStepDone(line, 0, 0));
    }

    [Fact]
    public void HidingPhyseosDropsOnlyThatLastTier()
    {
        var line = new RelicLine { TierCount = 3, Steps = ["Base", "Anemos", "Physeos"] };
        Assert.Equal(2, line.EffectiveTierCount(hidePhyseos: true));
        Assert.Equal(3, line.EffectiveTierCount(hidePhyseos: false));
        Assert.Equal(2, new RelicLine { TierCount = 2, Steps = ["Base", "Anemos"] }.EffectiveTierCount(hidePhyseos: true));
    }

    private static List<ShoppingMaterialRow> Build(string expansion, ExpansionSheet sheet, RelicLine line, Func<uint, uint> owned,
        Func<uint, bool>? isQuestDone = null)
    {
        var catalog = new RelicCatalog();
        Set(catalog, nameof(RelicCatalog.Lines), new List<RelicLine> { line });
        var ownership = new RelicOwnership(FfxivCollectSnapshot.Empty);
        var ids = sheet.Materials
            .Where(row => row.MaterialIds.Count > 0)
            .GroupBy(row => row.Material!)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<uint>)group.First().MaterialIds, StringComparer.OrdinalIgnoreCase);
        return ShoppingListBuilder.Build(expansion, sheet, RelicStatusService.Build(ownership, catalog), ownership, owned,
            new Dictionary<string, string>(), ids, isQuestDone: isQuestDone);
    }

    private static RelicLine WeaponLine() => new()
    {
        CollectType = "Test Weapons", Expansion = "ARR", Jobs = 2, TierCount = 1, Steps = ["Relic"], JobList = ["PLD", "WAR"], RelicIds = [1, 2],
    };

    private static RelicLine ToolLine() => new()
    {
        CollectType = "Test Tools", Expansion = "DoHDoL", Jobs = 11, TierCount = 1, Steps = ["Skysteel +1"], JobList = [.. ToolJobs],
        RelicIds = [.. Enumerable.Range(1, 11).Select(id => (uint)id)],
    };

    private static ExpansionMaterialRow ToolRow(string material, uint per, string? craftOf = null, string? role = null)
    {
        var jobs = new List<bool?>(new bool?[11]) { [1] = true };
        // Item ID 0 keeps the display-name lookup off the game's item sheet. All three rows share it,
        // so the owned count is the product's; only the needs are asserted.
        return new() { Step = "Skysteel +1", Material = material, PerUnit = per, Jobs = jobs, CraftOf = craftOf, Role = role, MaterialIds = [0], Obtain = "gather" };
    }

    private static ExpansionSheet Sheet(string id, params ExpansionMaterialRow[] rows) => new() { Materials = [.. rows] };

    private static RelicCatalog Catalog()
    {
        var catalog = new RelicCatalog();
        var armor = JsonSerializer.Deserialize<List<ArmorLine>>(File.ReadAllText(RepoFile("data", "extracted", "relic_armor.json")), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Set(catalog, nameof(RelicCatalog.ArmorLines), armor);
        return catalog;
    }

    private static void Set(RelicCatalog catalog, string property, object value) =>
        typeof(RelicCatalog).GetProperty(property, BindingFlags.Instance | BindingFlags.Public)!.SetValue(catalog, value);

    private static string RepoFile(string a, string b, string c, [CallerFilePath] string self = "") =>
        Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(self))!, a, b, c);
}
