using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class SyndonyMenuTests
{
    [Theory]
    [InlineData("Offer luminous crystals.", "Offer a Zodiac Weapon Zeta.", "Ask about luminous crystals.", "Nothing.")]
    [InlineData("Strahlende Kristalle abgeben", "Eine Zeta-Waffe abgeben", "Mehr über strahlende Kristalle erfahren", "Nichts")]
    [InlineData("Échanger des cristaux lumineux", "Échanger une arme du zodiaque zêta", "En savoir plus sur les cristaux lumineux", "Annuler")]
    [InlineData("発光性クリスタルの取引", "ゾディアックウェポン・ゼータの取引", "「発光性クリスタル」について", "キャンセル")]
    public void OnlyTheCrystalLineIsPicked(string crystals, params string[] others)
    {
        Assert.True(ScriptMatch.Same(crystals, crystals));
        Assert.All(others, other => Assert.False(ScriptMatch.Same(crystals, other)));
        Assert.All(others, other => Assert.False(ScriptMatch.Same(string.Empty, other)));
    }
}
