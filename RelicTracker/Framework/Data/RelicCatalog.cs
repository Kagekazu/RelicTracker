namespace RelicTracker.Framework;

public sealed class RelicLine
{
    public string CollectType { get; set; } = string.Empty;

    public string Expansion { get; set; } = string.Empty;

    public int Jobs { get; set; }

    public int TierCount { get; set; }

    public List<string> Steps { get; set; } = [];

    public List<string> JobList { get; set; } = [];

    public List<uint> RelicIds { get; set; } = [];

    public List<uint> AchievementIds { get; set; } = [];

    public List<List<uint>> RelicReplicaIds { get; set; } = [];

    public string ShortName { get; set; } = string.Empty;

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
    public string CollectType { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public int Pieces { get; set; }

    public List<uint> PieceIds { get; set; } = [];
}

public sealed class ArmorSet
{
    public string Name { get; set; } = string.Empty;

    public List<ArmorTier> Tiers { get; set; } = [];
}

public sealed class ArmorLine
{
    public string Expansion { get; set; } = string.Empty;

    public string LineName { get; set; } = string.Empty;

    public List<ArmorSet> Sets { get; set; } = [];

    [JsonIgnore]
    public IEnumerable<ArmorTier> AllTiers => Sets.SelectMany(set => set.Tiers);

    [JsonIgnore]
    public int TotalPieces => AllTiers.Sum(tier => tier.Pieces);
}

public sealed record ItemQuest(uint Quest, uint Item, int FromSequence = 0);

public sealed class StepQuests
{
    public List<uint> OneTime { get; set; } = [];

    public IReadOnlyList<uint> Repeatable { get; set; } = [];

    public List<uint> Prerequisites { get; set; } = [];

    public IReadOnlyList<uint> MainScenario { get; set; } = [];

    public IReadOnlyList<StepQuests> Slots { get; set; } = [];

    public IReadOnlyList<ItemQuest> ItemQuests { get; set; } = [];

    public StepQuests ForSlot(int slot) => slot >= 0 && slot < Slots.Count ? Slots[slot] : this;
}

public sealed record ShopExchange(uint Shop, uint Item, uint Cost = 0);

public sealed record SlotTrade(uint Shop, uint Item, List<ShopExchange> Before);

public sealed record StepTalk(
    uint CustomTalk, string Script, string? Option = null, string? Question = null,
    [property: JsonPropertyName("notOptions")] List<string>? NotOptionKeys = null)
{
    [JsonIgnore]
    public List<string> NotOptions => NotOptionKeys ?? [];
}

public sealed record ScriptMenu(string Script, string Option, List<string> NotOptions);

public sealed record StepTrade(uint Npc, uint Territory, List<SlotTrade> Slots, List<StepTalk>? Talks = null, ScriptMenu? Menu = null, bool JobBound = false);

public sealed record FarmStep(bool EquipPrevious);

public sealed record FarmItem(List<uint> Zones);

public sealed record OccultFarmItem(uint Territory, uint Content, uint Quest, uint[] Fates, uint[] CriticalEncounters);

public sealed record BookKill(uint BNpcName, int Count, uint[] Territories);

public sealed record BookDungeon(uint Content, uint Territory, int Level);

public sealed record BookFate(uint Fate, uint Territory);

public sealed record BookLeve(uint Leve, uint Territory);

// One Trials of the Braves book (RelicNote row); list order matches UIState.RelicNote's progress slots.
public sealed record ZodiacBook(uint EventItem, List<BookKill> Kills, List<BookDungeon> Dungeons, List<BookFate> Fates, List<BookLeve> Leves);

public sealed record GrindDuty(uint Content, uint Territory, int Level, int ContentType);

public sealed record MahatmaShop(uint Npc, uint Territory, uint CustomTalk, string Script);

// Nexus light / Zeta Mahatma: the duties that fill them, and Remon who sells Mahatma.
public sealed record ZodiacGrind(List<GrindDuty> Duties, MahatmaShop Mahatma);

public sealed record TomestonePrice(uint Tomestone, uint Cost);

public sealed record TomestoneDuty(uint Content, uint Territory, int Level, int ItemLevel, uint Reward);

public sealed record TomestoneFarming(Dictionary<uint, uint> Items, Dictionary<uint, TomestonePrice> Prices, Dictionary<uint, List<TomestoneDuty>> Duties);

public sealed record ResplendentTier(uint Material, uint PerCraft, uint Component, int MinCollectability);

public sealed record ResplendentSlot(List<ResplendentTier> Tiers, uint Final, uint Need, uint BestReward);

public sealed record ResplendentChain(uint Npc, uint Territory, uint Shop, uint ToolShop, List<ResplendentSlot> Slots);

public sealed record ComponentSource(uint Collectable, int MinCollectability, int PerCollectable);

public sealed record ExchangeComponent(uint Item, int Need, List<ComponentSource> Sources);

public sealed record GatheredItem(uint Item, int Need);

// A component bought with plain items at an item-exchange shop (SpecialShop), e.g. 10 gathered items for 1.
public sealed record ItemExchange(uint Item, int Need, uint Shop, uint CostItem, int CostCount, int ReceiveCount, uint Npc, uint Territory);

public sealed record ExchangeSlot(List<ExchangeComponent> Components, List<ItemExchange> ItemExchanges, List<GatheredItem> Gathered);

// One step's CollectablesShop (NPC and shop) and one slot per job.
public sealed record ExchangeStep(uint Npc, uint Territory, uint Shop, List<ExchangeSlot> Slots);

// Upgrade components traded for collectables at a CollectablesShop, per step.
public sealed record CollectableExchange(Dictionary<string, ExchangeStep> Steps);

public sealed record FateFarming(
    Dictionary<string, Dictionary<string, FarmStep>> Steps, Dictionary<uint, FarmItem> Items, int EscortRule, Dictionary<uint, OccultFarmItem> Occult);

public sealed class RelicCatalog
{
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

    public void Load()
    {
        Lines = BundledData.ReadJson<List<RelicLine>>("relic_lines.json") ?? [];
        if (Lines.Count > 0)
        {
            Expansions =
            [
                .. Lines
                    .Select(line => line.Expansion)
                    .Distinct(StringComparer.Ordinal)
            ];
            Svc.Log.Information("[RelicTracker] Loaded relic catalog: {LineCount} lines.", Lines.Count);
        }

        stepNotes = BundledData.ReadJson<Dictionary<string, Dictionary<string, string>>>(
                        "relic_step_notes.json")
                    ?? new(StringComparer.Ordinal);
        stepChecklists = BundledData.ReadJson<Dictionary<string, Dictionary<string, string>>>(
                             "relic_checklists.json")
                         ?? new(StringComparer.Ordinal);
        stepQuests = BundledData.ReadJson<Dictionary<string, Dictionary<string, StepQuests>>>("relic_actions.json")
                     ?? new(StringComparer.Ordinal);
        stepTrades = BundledData.ReadJson<Dictionary<string, Dictionary<string, StepTrade>>>("relic_trades.json")
                     ?? new(StringComparer.Ordinal);
        Farming = BundledData.ReadJson<FateFarming>("fate_farming.json");
        Books = BundledData.ReadJson<Dictionary<uint, ZodiacBook>>("zodiac_books.json") ?? [];
        Grind = BundledData.ReadJson<ZodiacGrind>("zodiac_grind.json");
        Tomestones = BundledData.ReadJson<TomestoneFarming>("tomestone_farming.json");
        Resplendent = BundledData.ReadJson<ResplendentChain>("resplendent_chain.json");
        Exchanges = BundledData.ReadJson<Dictionary<string, CollectableExchange>>("collectable_exchanges.json") ?? [];
        UltimateLines = BundledData.ReadJson<List<RelicLine>>("ultimate_weapons.json") ?? [];
        ArmorLines = BundledData.ReadJson<List<ArmorLine>>("relic_armor.json") ?? [];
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

    public static string LongName(string expansionId) => IsTools(expansionId) ? "Crafters & Gatherers" : expansionId;
}
