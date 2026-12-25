using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class GrowthPlanTests
{
    private const uint Crit = 27;
    private const uint Determination = 44;
    private const int Full = 180;

    private sealed class Window(int[] weapon, int weaponMax, int[]? shield = null, int sand = 200)
    {
        private readonly int[][] spent = shield is null ? [weapon] : [weapon, shield];
        private readonly int[][] targets = shield is null ? [[.. weapon]] : [[.. weapon], [.. shield]];
        private readonly bool belowHalf = weapon.Sum() + (shield?.Sum() ?? 0) < GrowthPlan.Half;
        private int sand = sand;
        private int treated;
        private int tab;

        public int[] Weapon => spent[0];
        public int[] Shield => spent[1];
        public int Allocations;

        private GrowthState State => new(true, tab == 1, sand, 200, treated, Stats(0, weaponMax), weaponMax * 2, shield is null ? [] : Stats(1, 26), shield is null ? 0 : 52);

        private GrowthStat[] Stats(int part, int max) =>
            [.. new uint[] { 19, 22, Crit, Determination, 45 }.Select((param, index) => new GrowthStat(param, targets[part][index], spent[part][index], max))];

        public GrowthMove Run(uint first, uint second, int goal)
        {
            for (var step = 0; step < 500; step++)
            {
                var state = State;
                var (move, index, value) = GrowthPlan.Next(state, [first, second], goal);
                switch (move)
                {
                    case GrowthMove.Treat:
                        Assert.True(state.Allocated + treated < (belowHalf ? GrowthPlan.Half : Full));
                        sand--;
                        treated = Math.Min(treated + 4, Full - state.Allocated);
                        break;
                    case GrowthMove.Tab:
                        tab = index;
                        break;
                    case GrowthMove.Set:
                        Assert.InRange(value, spent[tab][index], tab == 1 ? 26 : weaponMax);
                        targets[tab][index] = value;
                        break;
                    case GrowthMove.Allocate:
                        Assert.True(GrowthPlan.IsSet(state, [first, second]));
                        Assert.Equal(treated, targets.Sum(part => part.Sum()) - state.Allocated);
                        for (var part = 0; part < spent.Length; part++)
                        {
                            targets[part].CopyTo(spent[part], 0);
                        }

                        treated = 0;
                        Allocations++;
                        break;
                    default:
                        return move;
                }
            }

            return GrowthMove.Wait;
        }
    }

    [Fact]
    public void TwoVisitsFillTheTwoPickedStats()
    {
        var half = new Window([0, 0, 0, 0, 0], 90);
        Assert.Equal(GrowthMove.Close, half.Run(Crit, Determination, GrowthPlan.Half));
        Assert.Equal([0, 0, 90, 2, 0], half.Weapon);

        var full = new Window(half.Weapon, 90);
        Assert.Equal(GrowthMove.Close, full.Run(Crit, Determination, Full));
        Assert.Equal([0, 0, 90, 90, 0], full.Weapon);
        Assert.Equal((1, 1), (half.Allocations, full.Allocations));
    }

    [Fact]
    public void PaladinFillsSwordThenShield()
    {
        var half = new Window([0, 0, 0, 0, 0], 64, [0, 0, 0, 0, 0]);
        half.Run(Determination, Crit, GrowthPlan.Half);
        var full = new Window(half.Weapon, 64, half.Shield);

        Assert.Equal(GrowthMove.Close, full.Run(Determination, Crit, Full));
        Assert.Equal([0, 0, 64, 64, 0], full.Weapon);
        Assert.Equal([0, 0, 26, 26, 0], full.Shield);
    }

    [Fact]
    public void PointsAlreadySpentAreKept()
    {
        var window = new Window([40, 0, 0, 60, 0], 90);
        Assert.Equal(GrowthMove.Close, window.Run(Crit, Determination, Full));
        Assert.Equal([40, 0, 80, 60, 0], window.Weapon);
    }

    [Fact]
    public void RunningOutOfSandAllocatesWhatIsTreatedFirst()
    {
        var window = new Window([0, 0, 0, 0, 0], 90, sand: 5);
        Assert.Equal(GrowthMove.Short, window.Run(Crit, Determination, GrowthPlan.Half));
        Assert.Equal([0, 0, 20, 0, 0], window.Weapon);
    }

    [Fact]
    public void ACasterGetsTheMatchingStat() =>
        Assert.Equal((GrowthMove.Set, 1, 3), GrowthPlan.Next(new(true, false, 0, 0, 3, [new(6, 0, 0, 90), new(46, 0, 0, 90)], 180, [], 0), [45, 19], GrowthPlan.Half));

    [Fact]
    public void NothingIsClickedWhileTheWindowIsBusy() =>
        Assert.Equal(GrowthMove.Wait, GrowthPlan.Next(new(false, false, 9, 9, 9, [new(Crit, 0, 0, 90)], 90, [], 0), [Crit, Determination], Full).Move);
}
