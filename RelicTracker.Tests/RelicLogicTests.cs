using System.Reflection;
using ECommons.ExcelServices;
using RelicTracker.Framework;
using Xunit;

namespace RelicTracker.Tests;

public class RelicLogicTests
{
    [Theory]
    [InlineData(0, 1, 0, false)]
    [InlineData(79, 1, 79, false)]
    [InlineData(500, 2, 0, false)]
    [InlineData(5579, 12, 79, false)]
    [InlineData(5580, 12, 80, true)]
    [InlineData(9000, 12, 80, true)]
    public void MahatmaProgressDecodesLikeTheGame(int value, int mahatma, int resonance, bool complete)
    {
        Assert.Equal((mahatma, resonance, complete), ZodiacProgress.DecodeMahatma(value));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(2, 100)]
    [InlineData(3, 300)]
    [InlineData(4, 600)]
    [InlineData(255, 1200)]
    public void CrystalPasteHandedInFollowsTheQuestSequence(int sequence, int delivered)
    {
        Assert.Equal(delivered, PhantomProgress.PasteDelivered(sequence));
    }

    [Fact]
    public void AFinishedBookNeedsEveryKillAndObjective()
    {
        ZodiacBook book = new(2001298, [], [null!, null!, null!], [null!, null!, null!], [null!, null!, null!]);
        static ZodiacProgress.Book Progress(int kills, uint objectives) => new(1, 1, kills, 30, 0, 0, 0, new int[10], objectives);
        const uint All = 0b111_111_0111;
        Assert.True(ZodiacProgress.Finished(Progress(30, All), book));
        Assert.False(ZodiacProgress.Finished(Progress(29, All), book));
        Assert.False(ZodiacProgress.Finished(Progress(30, All & ~(1u << 8)), book));
    }

    [Fact]
    public void AnimaGrowthDecodesLikeTheGame()
    {
        Assert.Equal((0, 12), AnimaProgress.DecodeGrowth([0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 12, 0]));
        Assert.Equal((96, 20), AnimaProgress.DecodeGrowth([40, 30, 26, 0, 0, 0, 0, 0, 0, 0, 20, 1]));
        Assert.Equal((180, 0), AnimaProgress.DecodeGrowth([60, 40, 28, 0, 0, 30, 22, 0, 0, 0, 0, 1]));
        Assert.Null(AnimaProgress.DecodeGrowth([40, 30, 26, 0, 0, 0, 0, 0, 0, 0, 20, 0]));
    }

    private static readonly Job[] LucisJobs = [Job.CRP, Job.BSM, Job.ARM, Job.GSM, Job.LTW, Job.WVR, Job.ALC, Job.CUL, Job.MIN, Job.BTN, Job.FSH];

    [Fact]
    public void ProgressKeysKeepTheirSavedFormat()
    {
        // Changing these strings makes every player's saved progress unreadable.
        Assert.Equal("Zodiac|PLD|2", ProgressKeys.Step("Zodiac", Job.PLD, 2));
        Assert.Equal("Bozjan Armor|7", ProgressKeys.ArmorPiece("Bozjan Armor", 7));
    }

    [Theory]
    [InlineData("blanket", 10, false, true)]
    [InlineData("blanket", 10, true, false)]
    [InlineData("blanket", 3, true, true)]
    [InlineData("fisher", 10, true, true)]
    [InlineData("fisher", 3, true, false)]
    [InlineData("miner", 8, true, true)]
    [InlineData("miner", 9, true, false)]
    [InlineData("miner", 10, false, false)]
    public void ToolMaterialRowsReachTheRightJobs(string row, int slot, bool stepHasFisherSection, bool expected)
    {
        var jobs = new bool?[11];
        if (row == "fisher")
        {
            jobs[10] = true;
        }
        else if (row == "miner")
        {
            jobs[8] = true;
        }

        Assert.Equal(expected, ShoppingListBuilder.ToolMaterialAppliesToSlot(jobs, slot, stepHasFisherSection));
    }

    [Fact]
    public void LucisFarmsOnlyThePreferredFirstToolPerCategory()
    {
        var line = LucisLine();
        var skipped = LucisToolShortcut.SkippedSlots(line, Owning(), new Dictionary<string, string> { ["crafter"] = "CUL" });

        Assert.DoesNotContain(7, skipped);
        Assert.Equal(7, skipped.Count(slot => slot < 8));
        Assert.Equal(2, skipped.Count(slot => slot >= 8));
    }

    [Fact]
    public void LucisSkipsEveryCrafterOnceOneHasItsLucisTool()
    {
        var line = LucisLine();
        var ownership = Owning(ProgressKeys.Step(line.CollectType, Job.ALC, line.TierCount - 1));

        var skipped = LucisToolShortcut.SkippedSlots(line, ownership, null);

        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 7 }, skipped.Where(slot => slot < 8).Order());
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 7 }, LucisToolShortcut.SalvagerSlots(line, ownership).Where(slot => slot < 8));
    }

    [Fact]
    public void OwningALaterRelicCompletesEveryEarlierStep()
    {
        var line = new RelicLine
        {
            CollectType = "Test Weapons",
            Jobs = 2,
            TierCount = 3,
            JobList = [Job.PLD, Job.WAR],
            RelicIds = [1, 2, 3, 4, 5, 6],
        };
        var catalog = new RelicCatalog();
        typeof(RelicCatalog).GetProperty(nameof(RelicCatalog.Lines), BindingFlags.Instance | BindingFlags.Public)!
            .SetValue(catalog, new List<RelicLine> { line });

        var done = RelicStatusService.BuildStepDoneKeys(catalog, itemId => itemId == 6 ? 1u : 0u);

        Assert.Equal(
            new[] { "Test Weapons|WAR|0", "Test Weapons|WAR|1", "Test Weapons|WAR|2" },
            done.Order());
    }

    [Fact]
    public void OwnedUltimateWeaponIsSavedForItsJob()
    {
        var line = new RelicLine
        {
            CollectType = "Test Ultimate",
            Jobs = 2,
            TierCount = 1,
            JobList = [Job.PLD, Job.WAR],
            RelicIds = [10, 11],
        };
        var catalog = new RelicCatalog();
        typeof(RelicCatalog).GetProperty(nameof(RelicCatalog.UltimateLines), BindingFlags.Instance | BindingFlags.Public)!
            .SetValue(catalog, new List<RelicLine> { line });

        var done = RelicStatusService.BuildStepDoneKeys(catalog, itemId => itemId == 11 ? 1u : 0u);
        var ownership = new RelicOwnership(FfxivCollectSnapshot.Empty, inventoryDone: done);

        Assert.Equal(new[] { "Test Ultimate|WAR|0" }, done);
        Assert.False(ownership.IsStepDone(line, 0, 0));
        Assert.True(ownership.IsStepDone(line, 1, 0));
    }

    private static RelicLine LucisLine() => new()
    {
        CollectType = LucisToolShortcut.CollectType,
        Jobs = LucisJobs.Length,
        TierCount = 3,
        Steps = ["Mastercraft", "Supra", "Lucis"],
        JobList = [.. LucisJobs],
    };

    private static RelicOwnership Owning(params string[] stepKeys) =>
        new(FfxivCollectSnapshot.Empty, inventoryDone: new HashSet<string>(stepKeys, StringComparer.Ordinal));

    [Theory]
    [InlineData(null, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(79, false)]
    [InlineData(80, true)]
    [InlineData(500, false)]
    [InlineData(580, true)]
    [InlineData(5580, false)]
    public void NextMahatmaFollowsRemonsRule(int? value, bool needed) =>
        Assert.Equal(needed, ZodiacProgress.NeedsMahatma(value));

    [Theory]
    [InlineData(1, new[] { 2, 3, 0 }, 4, 1)]
    [InlineData(1, new[] { 2, 4, 0 }, 4, 0)]
    [InlineData(-1, new[] { 0, 3, 1 }, 4, 1)]
    [InlineData(2, new[] { 4, 4, 4 }, 4, 2)]
    [InlineData(-1, new[] { 4, 4 }, 4, 0)]
    public void DefaultJobSlotPrefersTheCurrentUnfinishedJob(int current, int[] nextTiers, int tiers, int expected) =>
        Assert.Equal(expected, RelicStatusService.DefaultJobSlot(current, nextTiers, tiers));
}
