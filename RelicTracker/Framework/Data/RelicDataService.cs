using System.Globalization;
using RelicTracker.Resources;
using RelicTracker.Resources.Materials;

namespace RelicTracker.Framework;

public sealed class RelicManifest
{
    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("sheetVersion")]
    public string SheetVersion { get; set; } = string.Empty;

    [JsonPropertyName("patch")]
    public string Patch { get; set; } = string.Empty;

    [JsonPropertyName("expansions")]
    public List<string> Expansions { get; set; } = [];
}

public sealed class ExpansionMaterialRow
{
    [JsonPropertyName("step")]
    public string? Step { get; set; }

    [JsonPropertyName("material")]
    public string? Material { get; set; }

    [JsonPropertyName("materialIds")]
    public List<uint> MaterialIds { get; set; } = [];

    [JsonPropertyName("jobs")]
    public List<bool?> Jobs { get; set; } = [];

    [JsonPropertyName("perUnit")]
    [JsonConverter(typeof(FlexibleDoubleJsonConverter))]
    public double? PerUnit { get; set; }

    [JsonIgnore]
    public uint PerUnitCount => (uint)Math.Max(0, Math.Round(PerUnit ?? 0));

    [JsonPropertyName("purchase")]
    public MaterialPurchase? Purchase { get; set; }

    [JsonPropertyName("role")]
    public string? Role { get; set; }

    [JsonPropertyName("craftOf")]
    public string? CraftOf { get; set; }

    // craft, gather, fish, buy, trade, or content
    [JsonPropertyName("obtain")]
    public string? Obtain { get; set; }

    // Currency for buy, token for trades, or a zone hint.
    [JsonPropertyName("obtainVia")]
    public string? ObtainVia { get; set; }

    [JsonPropertyName("buyAlternative")]
    public string? BuyAlternative { get; set; }

    [JsonPropertyName("buyAlternativeQuest")]
    public uint BuyAlternativeQuest { get; set; }

    // Needed once, before the first weapon of the step - not per job.
    [JsonPropertyName("oneTime")]
    public bool OneTime { get; set; }

    [JsonPropertyName("unlockQuest")]
    public uint UnlockQuest { get; set; }

    // Has a recipe although it's usually obtained another way (bought Anima crafts).
    [JsonPropertyName("craftable")]
    public bool Craftable { get; set; }

    [JsonPropertyName("hq")]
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
    [JsonPropertyName("currency")]
    public string Currency { get; set; } = string.Empty;

    [JsonPropertyName("unit")]
    public int Unit { get; set; }
}

public sealed class ExpansionSheet
{
    public string Id { get; set; } = string.Empty;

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

internal sealed class FlexibleDoubleJsonConverter : JsonConverter<double?>
{
    public override double? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.Null => null,
            JsonTokenType.Number => reader.GetDouble(),
            JsonTokenType.String => TryParse(reader.GetString()),
            var _ => null
        };

    public override void Write(Utf8JsonWriter writer, double? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteNumberValue(value.Value);
        }
    }

    private static double? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        text = text.Trim().Replace(",", string.Empty);
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    }
}

public sealed class RelicDataService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new FlexibleDoubleJsonConverter() }
    };

    public RelicManifest Manifest { get; private set; } = new();

    public Dictionary<string, ExpansionSheet> Expansions { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> MaterialSources { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, IReadOnlyList<uint>> MaterialIdsByName { get; private set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, List<ArmorCostRow>> ArmorCosts { get; } = new(StringComparer.Ordinal);

    public void Load()
    {
        Manifest = BundledData.ReadJson<RelicManifest>("manifest.json", JsonOptions) ?? new RelicManifest();
        MaterialSources = new(
            BundledData.ReadJson<Dictionary<string, string>>("material_sources.json", JsonOptions) ?? [],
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
            "tool_extra_materials.json",
            JsonOptions);
        if (extra is null)
        {
            return;
        }

        foreach ((var expansionId, var materials) in extra)
        {
            Expansions[expansionId] = new() { Id = expansionId, Materials = materials };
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
