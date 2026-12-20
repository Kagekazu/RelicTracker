using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class LightDutiesTests
{
    private const uint Turn4 = 110, Thornmarch = 67, Ifrit = 63, AurumVale = 5, TotoRak = 1, TamTara = 2;

    private static uint Pick(int level, uint[]? failed = null, uint[]? locked = null, bool mahatma = false) =>
        LightDuties.Pick(level, mahatma, (failed ?? []).ToHashSet(), duty => !(locked ?? []).Contains(duty));

    [Theory]
    [InlineData(100, Turn4)]
    [InlineData(99, Ifrit)]
    [InlineData(80, Ifrit)]
    [InlineData(79, TotoRak)]
    [InlineData(50, TotoRak)]
    public void TheJobsLevelDecides(int level, uint duty) => Assert.Equal(duty, Pick(level));

    [Theory]
    [InlineData(100, Turn4)]
    [InlineData(80, Ifrit)]
    [InlineData(79, TamTara)]
    [InlineData(70, TamTara)]
    [InlineData(69, TotoRak)]
    public void MahatmaUsesTamTaraFromLevelSeventy(int level, uint duty) => Assert.Equal(duty, Pick(level, mahatma: true));

    [Fact]
    public void ALockedOrFailedDutyMakesWayForTheNextOne()
    {
        Assert.Equal(Ifrit, Pick(100, locked: [Turn4]));
        Assert.Equal(Thornmarch, Pick(100, failed: [Turn4, Ifrit]));
        Assert.Equal(AurumVale, Pick(80, failed: [Ifrit, Thornmarch]));
        Assert.Equal(TotoRak, Pick(90, locked: [Thornmarch, Ifrit, AurumVale]));
        Assert.Equal(0u, Pick(50, failed: [TotoRak]));
    }
}
