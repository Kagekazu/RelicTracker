using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class ScriptMatchTests
{
    private static readonly (string, bool)[] English = [("Have", true), ("", false), ("and", true), ("", false), ("enhanced?", true)];
    private static readonly (string, bool)[] German = [("", false), ("und", true), ("", false), ("verstärken?", true)];

    [Theory]
    [InlineData("Have Curtana Atma and Holy Shield Atma enhanced?", true)]
    [InlineData("Have Bravura Atma enhanced?", true)]
    [InlineData("Abandon your attempt to recreate a Zodiac Weapon?", false)]
    [InlineData("Have Curtana Atma and Holy Shield Atma abandoned?", false)]
    public void EnglishTemplate(string shown, bool expected) => Assert.Equal(expected, ScriptMatch.Matches(English, shown));

    [Theory]
    [InlineData("Curtana Atma und Schild Atma verstärken?", true)]
    [InlineData("Bravura Atma verstärken?", true)]
    [InlineData("Bravura Atma aufgeben?", false)]
    public void GermanTemplateStartsWithTheItem(string shown, bool expected) => Assert.Equal(expected, ScriptMatch.Matches(German, shown));

    [Fact]
    public void SingleWeaponPromptMatchesTheOuterText() =>
        Assert.True(ScriptMatch.Matches([("Have", true), ("", false), ("enhanced?", true)], "Have Bravura Atma enhanced?"));
}
