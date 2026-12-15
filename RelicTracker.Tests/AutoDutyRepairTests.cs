using RelicTracker.IPC;
using Xunit;

namespace RelicTracker.Tests;

public class AutoDutyRepairTests
{
    private static string Profile(string name, string characters, bool pre, bool repair, int percent) => $$"""
        { "Name": "{{name}}", "CIDs": [{{characters}}], "Config": { "Loop": {
            "Pre": { "Enabled": {{(pre ? "true" : "false")}}, "Actions": [
                { "$type": "AutoDuty.Configurations.RetireLoopActionConfig, AutoDuty", "Enabled": true },
                { "$type": "AutoDuty.Configurations.RepairLoopActionConfig, AutoDuty", "AutoRepairPct": {{percent}}, "Enabled": {{(repair ? "true" : "false")}} }] },
            "Between": { "Enabled": false, "Actions": [] } } } }
        """;

    [Theory]
    [InlineData(1, true, true, 40)]
    [InlineData(2, true, true, 70)]
    [InlineData(1, true, false, null)]
    [InlineData(1, false, true, null)]
    public void FollowsThePlayersOwnRepairSetting(ulong character, bool pre, bool repair, int? expected)
    {
        var settings = $$"""{ "DefaultConfigName": "Main", "profileData": [{{Profile("Alts", "1", pre, repair, 40)}}, {{Profile("Main", "", true, true, 70)}}] }""";

        Assert.Equal(expected, AutoDutySettings.RepairPercent(settings, character));
    }
}
