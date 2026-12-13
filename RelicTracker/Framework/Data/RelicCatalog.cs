namespace RelicTracker.Framework;

public sealed class RelicLine
{
    [JsonPropertyName("collectType")]
    public string CollectType { get; set; } = string.Empty;

    [JsonPropertyName("expansion")]
    public string Expansion { get; set; } = string.Empty;

    [JsonPropertyName("jobs")]
    public int Jobs { get; set; }

    [JsonPropertyName("tierCount")]
    public int TierCount { get; set; }

    [JsonPropertyName("steps")]
    public List<string> Steps { get; set; } = [];

    [JsonPropertyName("jobList")]
    public List<string> JobList { get; set; } = [];

    [JsonPropertyName("relicIds")]
    public List<uint> RelicIds { get; set; } = [];

    [JsonPropertyName("achievementIds")]
    public List<uint> AchievementIds { get; set; } = [];

    [JsonPropertyName("relicReplicaIds")]
    public List<List<uint>> RelicReplicaIds { get; set; } = [];

    [JsonPropertyName("shortName")]
    public string ShortName { get; set; } = string.Empty;

    [JsonPropertyName("typeOrder")]
    public int TypeOrder { get; set; }

    public string StepName(int tierIndex) =>
        tierIndex >= 0 && tierIndex < Steps.Count ? Steps[tierIndex] : Resources.Loc.Format(Resources.Relics.RelicsStrings.StepNumber, tierIndex + 1);

    // Baldesion Arsenal upgrade: same as Eureka outside Eureka zones, and not a new relic for achievements.
    [JsonIgnore]
    public bool EndsWithOptionalPhyseos =>
        TierCount > 0
        && string.Equals(StepName(TierCount - 1), "Physeos", StringComparison.OrdinalIgnoreCase);

    public int EffectiveTierCount(bool hidePhyseos) =>
        hidePhyseos && EndsWithOptionalPhyseos ? Math.Max(0, TierCount - 1) : TierCount;

    public uint RelicId(int slotIndex, int tierIndex)
    {
        if (Jobs <= 0 || slotIndex < 0 || tierIndex < 0)
        {
            return 0;
        }

        var index = RelicIndex(slotIndex, tierIndex);
        return index >= 0 && index < RelicIds.Count ? RelicIds[index] : 0;
    }

    public IReadOnlyList<uint> RelicReplicas(int slotIndex, int tierIndex)
    {
        if (Jobs <= 0 || slotIndex < 0 || tierIndex < 0)
        {
            return [];
        }

        var index = RelicIndex(slotIndex, tierIndex);
        return index >= 0 && index < RelicReplicaIds.Count ? RelicReplicaIds[index] : [];
    }

    public void AddReplica(int relicIndex, uint itemId)
    {
        if (itemId == 0 || relicIndex < 0)
        {
            return;
        }

        while (RelicReplicaIds.Count <= relicIndex)
        {
            RelicReplicaIds.Add([]);
        }

        List<uint> replicas = RelicReplicaIds[relicIndex];
        if (!replicas.Contains(itemId))
        {
            replicas.Add(itemId);
        }
    }

    private int RelicIndex(int slotIndex, int tierIndex) => (tierIndex * Jobs) + slotIndex;
}

public sealed class ArmorTier
{
    [JsonPropertyName("collectType")]
    public string CollectType { get; set; } = string.Empty;

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("pieces")]
    public int Pieces { get; set; }

    [JsonPropertyName("pieceIds")]
    public List<uint> PieceIds { get; set; } = [];
}

public sealed class ArmorSet
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("tiers")]
    public List<ArmorTier> Tiers { get; set; } = [];
}

public sealed class ArmorLine
{
    [JsonPropertyName("expansion")]
    public string Expansion { get; set; } = string.Empty;

    [JsonPropertyName("lineName")]
    public string LineName { get; set; } = string.Empty;

    [JsonPropertyName("sets")]
    public List<ArmorSet> Sets { get; set; } = [];

    [JsonIgnore]
    public IEnumerable<ArmorTier> AllTiers => Sets.SelectMany(set => set.Tiers);

    [JsonIgnore]
    public int TotalPieces => AllTiers.Sum(tier => tier.Pieces);
}

public sealed record ItemQuest(
    [property: JsonPropertyName("quest")] uint Quest,
    [property: JsonPropertyName("item")] uint Item,
    [property: JsonPropertyName("fromSequence")] int FromSequence = 0);

public sealed class StepQuests
{
    [JsonPropertyName("oneTime")]
    public List<uint> OneTime { get; set; } = [];

    [JsonPropertyName("repeatable")]
    public List<uint> Repeatable { get; set; } = [];

    [JsonPropertyName("prerequisites")]
    public List<uint> Prerequisites { get; set; } = [];

    [JsonPropertyName("mainScenario")]
    public List<uint> MainScenario { get; set; } = [];

    [JsonPropertyName("slots")]
    public List<StepQuests> Slots { get; set; } = [];

    [JsonPropertyName("itemQuests")]
    public List<ItemQuest> ItemQuests { get; set; } = [];

    public StepQuests ForSlot(int slot) => slot >= 0 && slot < Slots.Count ? Slots[slot] : this;
}

public sealed record ShopExchange(
    [property: JsonPropertyName("shop")] uint Shop,
    [property: JsonPropertyName("item")] uint Item,
    [property: JsonPropertyName("cost")] uint Cost = 0);

public sealed record SlotTrade(
    [property: JsonPropertyName("shop")] uint Shop,
    [property: JsonPropertyName("item")] uint Item,
    [property: JsonPropertyName("before")] List<ShopExchange> Before);

public sealed record StepTalk(
    [property: JsonPropertyName("customTalk")] uint CustomTalk,
    [property: JsonPropertyName("script")] string Script,
    [property: JsonPropertyName("option")] string? Option = null,
    [property: JsonPropertyName("question")] string? Question = null,
    [property: JsonPropertyName("notOptions")] List<string>? NotOptionKeys = null)
{
    [JsonIgnore]
    public List<string> NotOptions => NotOptionKeys ?? [];
}

public sealed record ScriptMenu(
    [property: JsonPropertyName("script")] string Script,
    [property: JsonPropertyName("option")] string Option,
    [property: JsonPropertyName("notOptions")] List<string> NotOptions);

public sealed record StepTrade(
    [property: JsonPropertyName("npc")] uint Npc,
    [property: JsonPropertyName("territory")] uint Territory,
    [property: JsonPropertyName("slots")] List<SlotTrade> Slots,
    [property: JsonPropertyName("talks")] List<StepTalk>? Talks = null,
    [property: JsonPropertyName("menu")] ScriptMenu? Menu = null,
    [property: JsonPropertyName("jobBound")] bool JobBound = false);

public sealed record FarmStep([property: JsonPropertyName("equipPrevious")] bool EquipPrevious);

public sealed record FarmItem(
    [property: JsonPropertyName("zones")] List<uint> Zones,
    [property: JsonPropertyName("verified")] bool Verified);

public sealed record OccultFarmItem(
    [property: JsonPropertyName("territory")] uint Territory,
    [property: JsonPropertyName("content")] uint Content,
    [property: JsonPropertyName("quest")] uint Quest,
    [property: JsonPropertyName("fates")] uint[] Fates,
    [property: JsonPropertyName("criticalEncounters")] uint[] CriticalEncounters);

public sealed record BookKill(
    [property: JsonPropertyName("bnpcName")] uint BNpcName,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("territories")] uint[] Territories);

public sealed record BookDungeon(
    [property: JsonPropertyName("bnpcName")] uint BNpcName,
    [property: JsonPropertyName("content")] uint Content,
    [property: JsonPropertyName("territory")] uint Territory,
    [property: JsonPropertyName("level")] int Level);

public sealed record BookFate(
    [property: JsonPropertyName("fate")] uint Fate,
    [property: JsonPropertyName("territory")] uint Territory);

public sealed record BookLeve(
    [property: JsonPropertyName("leve")] uint Leve,
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("levemete")] uint Levemete,
    [property: JsonPropertyName("territory")] uint Territory);

// One Trials of the Braves book (RelicNote row); list order matches UIState.RelicNote's progress slots.
public sealed record ZodiacBook(
    [property: JsonPropertyName("eventItem")] uint EventItem,
    [property: JsonPropertyName("kills")] List<BookKill> Kills,
    [property: JsonPropertyName("dungeons")] List<BookDungeon> Dungeons,
    [property: JsonPropertyName("fates")] List<BookFate> Fates,
    [property: JsonPropertyName("leves")] List<BookLeve> Leves);

public sealed record GrindDuty(
    [property: JsonPropertyName("content")] uint Content,
    [property: JsonPropertyName("territory")] uint Territory,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("contentType")] int ContentType);

public sealed record MahatmaShop(
    [property: JsonPropertyName("npc")] uint Npc,
    [property: JsonPropertyName("territory")] uint Territory,
    [property: JsonPropertyName("customTalk")] uint CustomTalk,
    [property: JsonPropertyName("script")] string Script);

// Nexus light / Zeta Mahatma: the duties that fill them, and Remon who sells Mahatma.
public sealed record ZodiacGrind(
    [property: JsonPropertyName("duties")] List<GrindDuty> Duties,
    [property: JsonPropertyName("mahatma")] MahatmaShop Mahatma);

public sealed record TomestonePrice(
    [property: JsonPropertyName("tomestone")] uint Tomestone,
    [property: JsonPropertyName("cost")] uint Cost);

public sealed record TomestoneDuty(
    [property: JsonPropertyName("content")] uint Content,
    [property: JsonPropertyName("territory")] uint Territory,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("itemLevel")] int ItemLevel,
    [property: JsonPropertyName("reward")] uint Reward);

public sealed record TomestoneFarming(
    [property: JsonPropertyName("items")] Dictionary<uint, uint> Items,
    [property: JsonPropertyName("prices")] Dictionary<uint, TomestonePrice> Prices,
    [property: JsonPropertyName("duties")] Dictionary<uint, List<TomestoneDuty>> Duties);

public sealed record ResplendentTier(
    [property: JsonPropertyName("material")] uint Material,
    [property: JsonPropertyName("perCraft")] uint PerCraft,
    [property: JsonPropertyName("component")] uint Component,
    [property: JsonPropertyName("minCollectability")] int MinCollectability);

public sealed record ResplendentSlot(
    [property: JsonPropertyName("tiers")] List<ResplendentTier> Tiers,
    [property: JsonPropertyName("final")] uint Final,
    [property: JsonPropertyName("need")] uint Need,
    [property: JsonPropertyName("bestReward")] uint BestReward);

public sealed record ResplendentChain(
    [property: JsonPropertyName("npc")] uint Npc,
    [property: JsonPropertyName("territory")] uint Territory,
    [property: JsonPropertyName("shop")] uint Shop,
    [property: JsonPropertyName("toolShop")] uint ToolShop,
    [property: JsonPropertyName("slots")] List<ResplendentSlot> Slots);

public sealed record ComponentSource(
    [property: JsonPropertyName("collectable")] uint Collectable,
    [property: JsonPropertyName("minCollectability")] int MinCollectability,
    [property: JsonPropertyName("perCollectable")] int PerCollectable,
    [property: JsonPropertyName("requiredQuest")] uint RequiredQuest);

public sealed record ExchangeComponent(
    [property: JsonPropertyName("item")] uint Item,
    [property: JsonPropertyName("need")] int Need,
    [property: JsonPropertyName("sources")] List<ComponentSource> Sources);

public sealed record GatheredItem(
    [property: JsonPropertyName("item")] uint Item,
    [property: JsonPropertyName("need")] int Need);

// A component bought with plain items at an item-exchange shop (SpecialShop), e.g. 10 gathered items for 1.
public sealed record ItemExchange(
    [property: JsonPropertyName("item")] uint Item,
    [property: JsonPropertyName("need")] int Need,
    [property: JsonPropertyName("shop")] uint Shop,
    [property: JsonPropertyName("costItem")] uint CostItem,
    [property: JsonPropertyName("costCount")] int CostCount,
    [property: JsonPropertyName("receiveCount")] int ReceiveCount,
    [property: JsonPropertyName("npc")] uint Npc,
    [property: JsonPropertyName("territory")] uint Territory);

public sealed record ExchangeSlot(
    [property: JsonPropertyName("components")] List<ExchangeComponent> Components,
    [property: JsonPropertyName("itemExchanges")] List<ItemExchange> ItemExchanges,
    [property: JsonPropertyName("gathered")] List<GatheredItem> Gathered);

// One step's CollectablesShop (NPC and shop) and one slot per job.
public sealed record ExchangeStep(
    [property: JsonPropertyName("npc")] uint Npc,
    [property: JsonPropertyName("territory")] uint Territory,
    [property: JsonPropertyName("shop")] uint Shop,
    [property: JsonPropertyName("slots")] List<ExchangeSlot> Slots);

// Upgrade components traded for collectables at a CollectablesShop, per step.
public sealed record CollectableExchange(
    [property: JsonPropertyName("steps")] Dictionary<string, ExchangeStep> Steps);

public sealed record FateFarming(
    [property: JsonPropertyName("steps")] Dictionary<string, Dictionary<string, FarmStep>> Steps,
    [property: JsonPropertyName("items")] Dictionary<uint, FarmItem> Items,
    [property: JsonPropertyName("escortRule")] int EscortRule,
    [property: JsonPropertyName("occult")] Dictionary<uint, OccultFarmItem> Occult);

public sealed class RelicCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private Dictionary<string, Dictionary<string, string>> stepNotes = new(StringComparer.Ordinal);
    private Dictionary<string, Dictionary<string, string>> stepChecklists = new(StringComparer.Ordinal);
    private Dictionary<string, Dictionary<string, StepQuests>> stepQuests = new(StringComparer.Ordinal);
    private Dictionary<string, Dictionary<string, StepTrade>> stepTrades = new(StringComparer.Ordinal);

    public FateFarming? Farming { get; private set; }

    public Dictionary<uint, ZodiacBook> Books { get; private set; } = [];

    public ZodiacGrind? Grind { get; private set; }

    public TomestoneFarming? Tomestones { get; private set; }

    public ResplendentChain? Resplendent { get; private set; }

    public Dictionary<string, CollectableExchange> Exchanges { get; private set; } = [];

    public IReadOnlyList<RelicLine> Lines { get; private set; } = [];

    public IReadOnlyList<RelicLine> UltimateLines { get; private set; } = [];

    public IReadOnlyList<ArmorLine> ArmorLines { get; private set; } = [];

    public IReadOnlyList<string> Expansions { get; private set; } = [];

    public bool IsLoaded { get; private set; }

    public void Load()
    {
        Lines = BundledData.ReadJson<List<RelicLine>>("relic_lines.json", JsonOptions) ?? [];
        if (Lines.Count > 0)
        {
            Expansions =
            [
                .. Lines
                    .Select(line => line.Expansion)
                    .Distinct(StringComparer.Ordinal)
            ];
            IsLoaded = true;
            Svc.Log.Information("[RelicTracker] Loaded relic catalog: {LineCount} lines.", Lines.Count);
        }

        stepNotes = BundledData.ReadJson<Dictionary<string, Dictionary<string, string>>>(
                        "relic_step_notes.json",
                        JsonOptions)
                    ?? new(StringComparer.Ordinal);
        stepChecklists = BundledData.ReadJson<Dictionary<string, Dictionary<string, string>>>(
                             "relic_checklists.json", JsonOptions)
                         ?? new(StringComparer.Ordinal);
        stepQuests = BundledData.ReadJson<Dictionary<string, Dictionary<string, StepQuests>>>("relic_actions.json", JsonOptions)
                     ?? new(StringComparer.Ordinal);
        stepTrades = BundledData.ReadJson<Dictionary<string, Dictionary<string, StepTrade>>>("relic_trades.json", JsonOptions)
                     ?? new(StringComparer.Ordinal);
        Farming = BundledData.ReadJson<FateFarming>("fate_farming.json", JsonOptions);
        Books = BundledData.ReadJson<Dictionary<uint, ZodiacBook>>("zodiac_books.json", JsonOptions) ?? [];
        Grind = BundledData.ReadJson<ZodiacGrind>("zodiac_grind.json", JsonOptions);
        Tomestones = BundledData.ReadJson<TomestoneFarming>("tomestone_farming.json", JsonOptions);
        Resplendent = BundledData.ReadJson<ResplendentChain>("resplendent_chain.json", JsonOptions);
        Exchanges = BundledData.ReadJson<Dictionary<string, CollectableExchange>>("collectable_exchanges.json", JsonOptions) ?? [];
        UltimateLines = BundledData.ReadJson<List<RelicLine>>("ultimate_weapons.json", JsonOptions) ?? [];
        ArmorLines = BundledData.ReadJson<List<ArmorLine>>("relic_armor.json", JsonOptions) ?? [];
        if (ArmorLines.Count > 0)
        {
            Svc.Log.Information("[RelicTracker] Loaded {Count} relic armor lines.", ArmorLines.Count);
        }
    }

    public IEnumerable<ArmorLine> ArmorLinesFor(string expansionId) =>
        ArmorLines.Where(line => string.Equals(line.Expansion, expansionId, StringComparison.Ordinal));

    public string? StepChecklist(string series, string step, bool english = false) =>
        stepChecklists.TryGetValue(series, out var steps) && steps.TryGetValue(step, out var checklist)
            ? english ? checklist : Resources.DataText.Get("relic_checklists", checklist, series, step)
            : null;

    public StepQuests? QuestsFor(string collectType, string stepName) =>
        stepQuests.TryGetValue(collectType, out var steps) && steps.TryGetValue(stepName, out var quests) ? quests : null;

    public FarmStep? FarmFor(string collectType, string stepName) =>
        Farming?.Steps.TryGetValue(collectType, out var steps) == true && steps.TryGetValue(stepName, out var farm) ? farm : null;

    public StepTrade? TradeFor(string collectType, string stepName) =>
        stepTrades.TryGetValue(collectType, out var steps) && steps.TryGetValue(stepName, out var trade) ? trade : null;

    public string? StepNote(string collectType, string stepName)
    {
        if (!stepNotes.TryGetValue(collectType, out var byStep))
        {
            return null;
        }

        if (byStep.TryGetValue(stepName, out var note) && !string.IsNullOrWhiteSpace(note))
        {
            return Resources.DataText.Get("relic_step_notes", note, collectType, stepName);
        }

        return byStep.TryGetValue("_line", out var lineNote) && !string.IsNullOrWhiteSpace(lineNote)
            ? Resources.DataText.Get("relic_step_notes", lineNote, collectType, "_line")
            : null;
    }

    public void LinkCosmicStages()
    {
        try
        {
            WksCosmicTools.AttachStageReplicas(Lines);
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[RelicTracker] Could not link Cosmic tool stages from WKSCosmoToolClass.");
        }
    }

    public IEnumerable<RelicLine> LinesFor(string expansionId) =>
        Lines.Where(line => string.Equals(line.Expansion, expansionId, StringComparison.Ordinal));
}

internal static class ExpansionNames
{
    private const string ToolsId = "DoHDoL";

    public static bool IsTools(string? expansionId) => expansionId == ToolsId;

    public static string LongName(string expansionId) =>
        expansionId switch
        {
            "ARR" => "A Realm Reborn",
            "HW" => "Heavensward",
            "SB" => "Stormblood",
            "ShB" => "Shadowbringers",
            "EW" => "Endwalker",
            "DT" => "Dawntrail",
            ToolsId => "Crafters & Gatherers",
            _ => expansionId
        };
}
