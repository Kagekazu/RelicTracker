using RelicTracker.Runner;
using RelicTracker.Runner.Occult;
using Xunit;

namespace RelicTracker.Tests;

public class ArmorPlanTests
{
    private const int Best = 3;

    private static ArmorPiece[] Set(params int[] levels) => [.. levels.Select(level => new ArmorPiece(level))];

    private static string Text(IEnumerable<ArmorMove> moves) => string.Join(" ", moves.Select(move => $"{move.Kind}:{move.Slot}:{move.Tier}:{move.Amount}"));

    [Fact]
    public void BuysPiecesWithSilverAndFixativesWithGoldFirst()
    {
        var moves = ArmorPlan.Moves(Set(-1, -1, -1, -1, -1), new(9_000, 4_000, 0), Best);
        Assert.Equal("BuyPiece:0:0:1 BuyPiece:1:0:1 BuyWithGold:-1:-1:2", Text(moves));
    }

    [Fact]
    public void SilverWaitsForTheMissingPieces()
    {
        var moves = ArmorPlan.Moves(Set(0, 0, 0, 0, -1), new(3_900, 0, 0), Best);
        Assert.Empty(moves);
    }

    [Fact]
    public void NoPieceMovesOnBeforeTheWholeSetIsThere()
    {
        var moves = ArmorPlan.Moves(Set(1, 0, 0, 1, 1), new(0, 0, 7), Best);
        Assert.Equal("Upgrade:1:1:1 Upgrade:2:1:1", Text(moves));
    }

    [Fact]
    public void AFullSetIsUpgradedThroughEveryTier()
    {
        var moves = ArmorPlan.Moves(Set(0, 0, 0, 0, 0), new(0, 0, 75), Best);
        Assert.Equal(15, moves.Count);
        Assert.Equal([1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 3, 3, 3, 3, 3], moves.Select(move => move.Tier));
    }

    [Fact]
    public void OneStageBuysNoFixativesForLaterStages()
    {
        var moves = ArmorPlan.Moves(Set(0, 0, 0, 0, 0), new(9_999, 9_999, 10), 1);
        Assert.Equal(5, moves.Where(move => move.Kind == ArmorMoveKind.BuyWithGold).Sum(move => move.Amount));
        Assert.DoesNotContain(moves, move => move.Kind == ArmorMoveKind.BuyWithSilver);
        Assert.Equal(5, moves.Count(move => move.Kind == ArmorMoveKind.Upgrade));
    }

    [Fact]
    public void MeldedPiecesAreLeftOut()
    {
        ArmorPiece[] pieces = [new(0, Blocked: true), .. Set(3, 3, 3, 3)];
        Assert.Empty(ArmorPlan.Moves(pieces, new(9_999, 9_999, 99), Best));
        Assert.True(ArmorPlan.Complete(pieces, Best));
        Assert.False(ArmorPlan.WorthTheTrip(pieces, new(9_999, 9_999, 99), Best));
    }

    [Fact]
    public void AnArcanautPieceIsSwappedInsteadOfBought()
    {
        ArmorPiece[] pieces = [new(-1, Swap: 2), .. Set(2, 2, 2, 2)];
        Assert.Equal("Swap:0:2:1", Text(ArmorPlan.Moves(pieces, new(4_000, 0, 0), 2)));
        Assert.Empty(ArmorPlan.Moves([new(2, Swap: 1)], new(0, 0, 0), Best));
    }

    [Theory]
    [InlineData(7_999, 0, false)]
    [InlineData(8_000, 0, true)]
    [InlineData(0, 7_679, false)]
    [InlineData(0, 7_680, true)]
    public void GoesToCampWithAFullPurse(int silver, int gold, bool goes) =>
        Assert.Equal(goes, ArmorPlan.WorthTheTrip(Set(-1, -1, -1, -1, -1), new(silver, gold, 0), Best));

    [Fact]
    public void GoesToCampAsSoonAsTheStageCanBeFinished()
    {
        Assert.True(ArmorPlan.WorthTheTrip(Set(0, 0, 0, 0, -1), new(4_000, 0, 0), Best));
        Assert.False(ArmorPlan.WorthTheTrip(Set(2, 2, 2, 2, 2), new(1_200, 0, 8), Best));
        Assert.True(ArmorPlan.WorthTheTrip(Set(3, 3, 3, 3, 2), new(1_200, 0, 7), Best));
    }

    [Fact]
    public void EveryTripRaisesTheWorthUntilTheSetIsDone()
    {
        var levels = new[] { -1, -1, -1, -1, -1 };
        ArmorPurse purse = new(0, 0, 0);
        var trips = 0;
        while (!ArmorPlan.Complete(Set(levels), Best))
        {
            Assert.True(++trips < 40);
            while (!ArmorPlan.WorthTheTrip(Set(levels), purse, Best))
            {
                purse = purse with { Silver = purse.Silver + 300, Gold = purse.Gold + 100 };
                Assert.True(purse.Silver <= 9_999 && purse.Gold <= 9_999);
            }

            var before = ArmorPlan.Worth(Set(levels), purse);
            foreach (var move in ArmorPlan.Moves(Set(levels), purse, Best))
            {
                switch (move.Kind)
                {
                    case ArmorMoveKind.BuyPiece:
                        purse = purse with { Silver = purse.Silver - 4_000 };
                        levels[move.Slot] = 0;
                        break;
                    case ArmorMoveKind.BuyWithGold:
                        purse = purse with { Gold = purse.Gold - (1_920 * move.Amount), Fixatives = purse.Fixatives + move.Amount };
                        break;
                    case ArmorMoveKind.BuyWithSilver:
                        purse = purse with { Silver = purse.Silver - (1_200 * move.Amount), Fixatives = purse.Fixatives + move.Amount };
                        break;
                    case ArmorMoveKind.Upgrade:
                        purse = purse with { Fixatives = purse.Fixatives - new[] { 0, 3, 4, 8 }[move.Tier] };
                        levels[move.Slot] = move.Tier;
                        break;
                }

                Assert.True(purse is { Silver: >= 0, Gold: >= 0, Fixatives: >= 0 });
            }

            Assert.True(ArmorPlan.Worth(Set(levels), purse) > before);
        }

        Assert.Equal(0, purse.Fixatives);
    }

    [Theory]
    [InlineData("Exchange 4,800 Enlightenment Silver Obols for the following item?", 4_800, true)]
    [InlineData("4.800 Weißsilbermünzen gegen folgenden Gegenstand tauschen?", 4_800, true)]
    [InlineData("Exchange 120 Arcane Amulets for the following item?", 4_800, false)]
    [InlineData("Exchange 14,800 Enlightenment Silver Obols for the following item?", 4_800, false)]
    public void OnlyThePriceItExpectsIsPaid(string question, int price, bool pays) => Assert.Equal(pays, ScriptMatch.HasNumber(question, price));

    [Theory]
    [InlineData(new uint[] { 1, 2, 3 }, new uint[] { 1, 9, 3 }, true)]
    [InlineData(new uint[] { 1, 2, 3 }, new uint[] { 1, 2, 3 }, false)]
    [InlineData(new uint[] { 1, 2, 3 }, new uint[] { 8, 9, 3 }, false)]
    [InlineData(new uint[] { 1, 2, 3 }, new uint[] { 1, 0, 3 }, false)]
    public void SavesTheGearsetOnlyWhenNothingButTheUpgradeChanged(uint[] saved, uint[] worn, bool save) =>
        Assert.Equal(save, ArmorPlan.OnlyUpgradesChanged(saved, worn, new HashSet<int> { 1 }));
}
