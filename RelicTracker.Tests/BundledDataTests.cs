using System.Text.Json;
using RelicTracker.Framework;
using Xunit;

namespace RelicTracker.Tests;

// The plugin reads these through these records; a shape change would leave buttons silently missing in game.
public class BundledDataTests
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    private static T Load<T>(string file, [System.Runtime.CompilerServices.CallerFilePath] string source = "")
    {
        var path = Path.Combine(Path.GetDirectoryName(source)!, "..", "data", "extracted", file);
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options)!;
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
    }

    [Fact]
    public void FarmingLoadsIntoItsRecord()
    {
        var farming = Load<FateFarming>("fate_farming.json");
        Assert.True(farming.Steps["A Relic Reborn"]["Atma"].EquipPrevious);
        Assert.Contains(134u, farming.Items[7858].Zones);
    }
}
