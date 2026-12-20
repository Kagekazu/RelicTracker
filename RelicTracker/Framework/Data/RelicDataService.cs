using RelicTracker.Resources;
using RelicTracker.Resources.Materials;
using RelicTracker.Resources.Names;

namespace RelicTracker.Framework;

public sealed class RelicManifest
{
    public string SheetVersion { get; set; } = string.Empty;
}

public sealed class ExpansionMaterialRow
{
    public string? Step { get; set; }

    public string? Material { get; set; }

    public List<uint> MaterialIds { get; set; } = [];

    public List<bool?> Jobs { get; set; } = [];

    public uint PerUnit { get; set; }

    public MaterialPurchase? Purchase { get; set; }

    public string? Role { get; set; }

    public uint CraftOfId { get; set; }

    public string? Obtain { get; set; }

    public MaterialVia? ObtainVia { get; set; }

    public MaterialVia? BuyAlternative { get; set; }

    public uint BuyAlternativeQuest { get; set; }

    public bool OneTime { get; set; }

    public uint UnlockQuest { get; set; }

    public bool Craftable { get; set; }

    public bool Hq { get; set; }

    [JsonIgnore]
    public uint ItemId => MaterialIds.Count > 0 ? MaterialIds[0] : 0;

    [JsonIgnore]
    public string ObtainLabel => MaterialObtain.Label(Obtain, ObtainVia);
}

public enum MaterialVia
{
    Gil,
    Tomestones,
    Scrips,
    Diadem,
    [JsonStringEnumMemberName("GC seals")] GcSeals,
    [JsonStringEnumMemberName("Bicolor Gemstones")] BicolorGemstones,
    [JsonStringEnumMemberName("Hunt seals")] HuntSeals,
    [JsonStringEnumMemberName("Market Board")] MarketBoard,
    CalamitySalvager,
}

public static class MaterialObtain
{
    public static string Name(MaterialVia via) => via switch
    {
        MaterialVia.Gil => NamesStrings.Gil,
        MaterialVia.Tomestones => NamesStrings.Tomestones,
        MaterialVia.Scrips => NamesStrings.Scrips,
        MaterialVia.Diadem => NamesStrings.Diadem,
        MaterialVia.GcSeals => NamesStrings.GCseals,
        MaterialVia.BicolorGemstones => NamesStrings.BicolorGemstones,
        MaterialVia.HuntSeals => NamesStrings.Huntseals,
        MaterialVia.MarketBoard => NamesStrings.MarketBoard,
        MaterialVia.CalamitySalvager => NamesStrings.CalamitySalvager,
        _ => via.ToString(),
    };

    public static string Label(string? obtain, MaterialVia? via) => obtain switch
    {
        "buy" => via is { } shop ? Loc.Format(MaterialsStrings.BuyVia, Name(shop)) : MaterialsStrings.Buy,
        "craft" => MaterialsStrings.Craft,
        "gather" => via is { } place ? Loc.Format(MaterialsStrings.GatherVia, Name(place)) : MaterialsStrings.Gather,
        "fish" => MaterialsStrings.Fish,
        "trade" => via is { } token ? Loc.Format(MaterialsStrings.TradeVia, Name(token)) : MaterialsStrings.Trade,
        "content" => MaterialsStrings.ContentDrop,
        _ => string.Empty,
    };
}

public sealed class MaterialPurchase
{
    public string Currency { get; set; } = string.Empty;

    public int Unit { get; set; }
}

public sealed class ExpansionSheet
{
    public List<ExpansionMaterialRow> Materials { get; set; } = [];
}

public sealed class ArmorCostRow
{
    public required string CollectType { get; init; }

    public required uint CurrencyId { get; init; }

    public required string Currency { get; init; }

    public required int Sets { get; init; }

    public string? Note { get; init; }

    public uint[] SlotPrices { get; } = new uint[ArmorCostCalculator.PiecesPerSet];

    public uint AllTotal => (uint)(SlotPrices.Sum(price => price) * Sets);
}

public sealed class RelicDataService
{
    public RelicManifest Manifest { get; private set; } = new();

    public Dictionary<string, ExpansionSheet> Expansions { get; } = new(StringComparer.Ordinal);

    public Dictionary<uint, string> MaterialSources { get; private set; } = [];

    public Dictionary<string, List<ArmorCostRow>> ArmorCosts { get; } = new(StringComparer.Ordinal);

    public void Load()
    {
        Manifest = BundledData.ReadJson<RelicManifest>("manifest.json") ?? new RelicManifest();
        MaterialSources = BundledData.ReadJson<Dictionary<uint, string>>("material_sources.json") ?? [];
        LoadMaterials();
        Svc.Log.Information(
            "[RelicTracker] Loaded relic materials for {ExpansionCount} expansions.",
            Expansions.Count);
    }

    private void LoadMaterials()
    {
        var extra = BundledData.ReadJson<Dictionary<string, List<ExpansionMaterialRow>>>(
            "tool_extra_materials.json");
        if (extra is null)
        {
            return;
        }

        foreach ((var expansionId, var materials) in extra)
        {
            Expansions[expansionId] = new() { Materials = materials };
        }
    }
}
