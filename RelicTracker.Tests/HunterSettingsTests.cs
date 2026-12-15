using RelicTracker.IPC;
using Xunit;

namespace RelicTracker.Tests;

public class HunterSettingsTests
{
    [Theory]
    [InlineData("""{ "Fighter": 0, "FightJob": 31, "AfterHunt": 2 }""", false, true, true)]
    [InlineData("""{ "Fighter": 1, "FightJob": 0, "AfterHunt": 0 }""", true, false, false)]
    [InlineData("{}", false, false, false)]
    public void ReadsWhatAHuntWouldDo(string settings, bool bossMod, bool swaps, bool leaves) =>
        Assert.Equal(new HunterSettings(bossMod, swaps, leaves), HunterSettings.Read(settings));
}
