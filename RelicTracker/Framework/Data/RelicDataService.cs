using RelicTracker.Resources;
using RelicTracker.Resources.Materials;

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

    public string? CraftOf { get; set; }

    // craft, gather, fish, buy, trade, or content
    public string? Obtain { get; set; }

    // Currency for buy, token for trades, or a zone hint.
    public string? ObtainVia { get; set; }

    public string? BuyAlternative { get; set; }

    public uint BuyAlternativeQuest { get; set; }

    // Needed once, before the first weapon of the step - not per job.
    public bool OneTime { get; set; }

    public uint UnlockQuest { get; set; }

    // Has a recipe although it's usually obtained another way (bought Anima crafts).
    public bool Craftable { get; set; }

    public bool Hq { get; set; }

    [JsonIgnore]
    public string ObtainLabel => MaterialObtain.Label(Obtain, ObtainVia);
}

public static class MaterialObtain
{
    public static string Label(string? obtain, string? via)
    {
        var hasVia = !string.IsNullOrWhiteSpace(via);
        return obtain switch
        {
            "buy" => hasVia ? Loc.Format(MaterialsStrings.BuyVia, GameText.Name(via)) : MaterialsStrings.Buy,
            "craft" => MaterialsStrings.Craft,
            "gather" => hasVia ? Loc.Format(MaterialsStrings.GatherVia, GameText.Name(via)) : MaterialsStrings.Gather,
            "fish" => MaterialsStrings.Fish,
            "trade" => hasVia ? Loc.Format(MaterialsStrings.TradeVia, GameText.Name(via)) : MaterialsStrings.Trade,
            "content" => MaterialsStrings.ContentDrop,
            _ => string.Empty,
        };
    }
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

    public Dictionary<string, string> MaterialSources { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, IReadOnlyList<uint>> MaterialIdsByName { get; private set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, List<ArmorCostRow>> ArmorCosts { get; } = new(StringComparer.Ordinal);

    public void Load()
    {
        Manifest = BundledData.ReadJson<RelicManifest>("manifest.json") ?? new RelicManifest();
        MaterialSources = new(
            BundledData.ReadJson<Dictionary<string, string>>("material_sources.json") ?? [],
            StringComparer.OrdinalIgnoreCase);
        LoadMaterials();
        BuildMaterialIdIndex();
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

    private void BuildMaterialIdIndex()
    {
        Dictionary<string, List<uint>> byName = new(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in Expansions.Values)
        {
            foreach (var row in sheet.Materials)
            {
                var name = row.Material?.Trim();
                if (string.IsNullOrWhiteSpace(name) || row.MaterialIds.Count == 0 || byName.ContainsKey(name))
                {
                    continue;
                }

                byName[name] = [.. row.MaterialIds];
            }
        }

        MaterialIdsByName = byName.ToDictionary(
            entry => entry.Key,
            entry => (IReadOnlyList<uint>)entry.Value,
            StringComparer.OrdinalIgnoreCase);
    }
}
