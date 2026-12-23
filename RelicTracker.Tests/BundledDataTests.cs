using System.Text.Json;
using System.Text.Json.Serialization;
using RelicTracker.Framework;
using Xunit;

namespace RelicTracker.Tests;

public class BundledDataTests
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() } };

    private static T Load<T>(string file, [System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        var path = Path.Combine(Path.GetDirectoryName(source)!, "..", "data", "extracted", file);
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options)!;
    }

    [Theory]
    [InlineData("bossmod_fate_preset.json")]
    [InlineData("bossmod_leve_preset.json")]
    public void PresetHasOneRotationForEveryJob(string preset)
    {
        var modules = Load<JsonElement>(Path.Combine("..", preset)).GetProperty("Modules").EnumerateObject().Select(module => module.Name).ToArray();
        var jobs = Load<List<RelicLine>>("relic_lines.json").Single(line => line.CollectType == "Phantom Weapons").JobList;
        Assert.All(jobs, job => Assert.Single(modules, module => module.EndsWith(job.ToString(), StringComparison.Ordinal)));
    }

    [Fact]
    public void ChecklistMarkersBecomeKindsInEveryLanguage()
    {
        foreach (var culture in new[] { "", ".de", ".fr", ".ja", ".ko", ".zh-Hans", ".zh-Hant" })
        {
            var lines = Load<Dictionary<string, Dictionary<string, string>>>(Path.Combine("..", $"relic_checklists{culture}.json"))
                .Values.SelectMany(steps => steps.Values).SelectMany(ChecklistLine.Parse).ToArray();
            Assert.Equal(6, lines.Count(line => line.Kind == ChecklistKind.Once));
            Assert.Contains(lines, line => line.Kind == ChecklistKind.TurnIn);
            Assert.DoesNotContain(lines, line => line.Text.Contains('{'));
        }
    }

    [Fact]
    public void TradesLoadIntoTheirRecords()
    {
        var trades = Load<Dictionary<string, Dictionary<string, StepTrade>>>("relic_trades.json");
        Assert.Equal(1006972u, trades["Lucis Tools"]["Supra"].Npc);
        Assert.NotEmpty(trades["A Relic Reborn"]["Atma"].Talks!);
        Assert.NotNull(trades["Eureka Weapons"]["Base"].Menu);
    }

    [Fact]
    public void QuestStepsLoadIntoTheirRecords()
    {
        var quests = Load<Dictionary<string, Dictionary<string, StepQuests>>>("relic_actions.json");
        Assert.Contains(361u, quests["A Relic Reborn"]["Zodiac"].OneTime);
        Assert.Equal(10, quests["A Relic Reborn"]["Relic"].Slots.Count);
        Assert.Equal([539u], quests["Lucis Tools"]["Mastercraft"].ForSlot(0).OneTime);
        Assert.Equal([1423u], quests["Lucis Tools"]["Supra"].Prerequisites);
    }

    [Fact]
    public void FarmingLoadsIntoItsRecord()
    {
        var farming = Load<FateFarming>("fate_farming.json");
        Assert.True(farming.Steps["A Relic Reborn"]["Atma"].EquipPrevious);
        Assert.Equal([180u], farming.Items[7858].Zones);
        Assert.All(farming.Items.Values, item => Assert.NotEmpty(item.Zones));
        Assert.Equal([401u, 397u], farming.Items[31573].Zones);
        Assert.True(farming.Steps["Resistance Weapons"]["Augmented"].AcceptFirst);
        Assert.Equal((1111u, "Support"), (farming.Duties[31576][0].Territory, farming.Duties[31576][0].Mode));
    }

    [Fact]
    public void BooksLoadIntoTheirRecords()
    {
        var books = Load<Dictionary<uint, ZodiacBook>>("zodiac_books.json");
        Assert.Equal(9, books.Count);
        Assert.All(books.Values, book => Assert.Equal((10, 3, 3, 3), (book.Kills.Count, book.Dungeons.Count, book.Fates.Count, book.Leves.Count)));
        Assert.Equal(2001298u, books[1].EventItem);
    }

    [Fact]
    public void TomestoneFarmingLoadsIntoItsRecord()
    {
        var farming = Load<TomestoneFarming>("tomestone_farming.json");
        Assert.Equal(28u, farming.Items[1]);
        Assert.Equal(new TomestonePrice(1, 500), farming.Prices[38420]);
        Assert.Equal(2u, farming.Prices[46850].Tomestone);
        Assert.Equal((1110u, 150u), (farming.Duties[1][0].Territory, farming.Duties[1][0].Reward));
    }

    [Theory]
    [InlineData(9540u, 65892u)] // Sacred Spring Water: Wherefore Art Thou, Zodiac
    [InlineData(7885u, 0u)] // Superior Enchanted Ink
    public void ShopMaterialsNameTheQuestThatUnlocksThem(uint item, uint quest)
    {
        var rows = Load<Dictionary<string, List<ExpansionMaterialRow>>>("tool_extra_materials.json").Values.SelectMany(list => list);
        Assert.Equal(quest, rows.First(row => row.ItemId == item && row.Obtain == "buy").BuyAlternativeQuest);
    }

    [Fact]
    public void ResplendentChainLoadsIntoItsRecord()
    {
        var chain = Load<ResplendentChain>("resplendent_chain.json");
        Assert.Equal((1027566u, 820u), (chain.Npc, chain.Territory));
        Assert.Equal([33186u, 33194u, 33202u], chain.Slots[0].Tiers.Select(tier => tier.Material));
        Assert.Equal((33210u, 60u, 2u), (chain.Slots[0].Final, chain.Slots[0].Need, chain.Slots[0].BestReward));
    }

    [Fact]
    public void EveryLabelStillFindsItsProperty()
    {
        Assert.NotEqual(string.Empty, Load<RelicManifest>("manifest.json").SheetVersion);
        var ultimate = Load<List<RelicLine>>("ultimate_weapons.json")[0];
        Assert.True(ultimate.Jobs > 0 && ultimate.RelicIds.Count > 0);
        Assert.All(Load<List<RelicLine>>("relic_lines.json"), line => Assert.True(line.Steps.Count > 0 && line.JobList.Count == line.Jobs && line.RelicIds.Count > 0));
        Assert.Contains(Load<Dictionary<string, List<ExpansionMaterialRow>>>("tool_extra_materials.json")["DoHDoL"], row => row is { Hq: true, PerUnit: > 0, Role: "craft" });
        Assert.Contains(Load<Dictionary<string, Dictionary<string, StepTrade>>>("relic_trades.json").Values.SelectMany(steps => steps.Values), trade => trade.Menu is { NotOptions.Count: > 0 });
        Assert.NotEmpty(Load<Dictionary<string, CollectableExchange>>("collectable_exchanges.json").Values.SelectMany(line => line.Steps.Values).SelectMany(step => step.Slots).SelectMany(slot => slot.Components).SelectMany(part => part.Sources));
    }

    [Fact]
    public void GrindLoadsIntoItsRecord()
    {
        var grind = Load<ZodiacGrind>("zodiac_grind.json");
        Assert.Equal(5u, grind.Duties[0].Content);
        Assert.Equal(1011791u, grind.Mahatma.Npc);
    }

    [Fact]
    public void ExchangesLoadIntoTheirRecords()
    {
        var exchanges = Load<Dictionary<string, CollectableExchange>>("collectable_exchanges.json");
        var exchange = exchanges["Splendorous Tools"].Steps["Augmented"];
        Assert.Equal(1045069u, exchange.Npc);
        var carpenter = exchange.Slots[0].Components.Single();
        Assert.Equal((38772u, 60, 38756u, 900, 3), (carpenter.Item, carpenter.Need, carpenter.Sources[0].Collectable, carpenter.Sources[0].MinCollectability, carpenter.Sources[0].PerCollectable));
        Assert.Equal((39809u, 193, 70303u), exchanges["Splendorous Tools"].Steps["Chora-Zoi's"].Slots[10].Components[0].Sources.Select(source => (source.Collectable, source.MinCollectability, source.RequiredQuest)).Single());
        var miner = exchanges["Skysteel Tools"].Steps["Augmented Dragonsung"].Slots[8].ItemExchanges.Single();
        Assert.Equal((30335u, 50, 1770303u, 31127u, 10), (miner.Item, miner.Need, miner.Shop, miner.CostItem, miner.CostCount));
    }

    [Fact]
    public void EveryCountedMaterialBelongsToARelicStage()
    {
        var lines = Load<List<RelicLine>>("relic_lines.json");
        var materials = Load<Dictionary<string, List<ExpansionMaterialRow>>>("tool_extra_materials.json");
        var orphans = materials
            .SelectMany(pair => pair.Value.Where(row => row.MaterialIds.Count > 0)
                .Where(row => !lines.Any(line => line.Expansion == pair.Key && line.Steps.Contains(row.Step?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase)))
                .Select(row => $"{pair.Key}: {row.Step} / {row.Material}"))
            .ToArray();
        Assert.Empty(orphans);
    }
}
