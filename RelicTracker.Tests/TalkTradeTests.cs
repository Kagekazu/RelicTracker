using RelicTracker.Runner;
using Xunit;

namespace RelicTracker.Tests;

public class TalkTradeTests
{
    private bool done;
    private const string Main = "Relic Weapon Zenith Enhancement";
    private const string Weapon = "Curtana Zenith";
    private long now;

    private sealed class FakeNpc : ITradeWorld
    {
        public bool Travelling => false;
        public string? TravelError => null;
        public bool ShopOpen => false;
        public uint? DialogItem => null;
        public string? QuestionText { get; set; }
        public IReadOnlyList<string>? ListEntries { get; set; }
        public string[] MainMenu = ["Talk", Main, "Leave"];
        public string[] Relics = [$"{Weapon} and Holy Shield Zenith.", "Nothing."];
        public string Question = $"Have {Weapon} and Holy Shield Zenith enhanced?";
        public bool SkipMainMenu;
        public bool MenuOpensWindow;
        public List<string> Picked = [];
        public List<bool> Answers = [];

        public string? StartTravel() => null;
        public bool Interact()
        {
            ListEntries = SkipMainMenu ? Relics : MainMenu;
            return true;
        }

        public bool SelectListEntry(int index)
        {
            var picked = ListEntries![index];
            Picked.Add(picked);
            if (picked == Main)
            {
                ListEntries = MenuOpensWindow ? null : Relics;
            }
            else
            {
                ListEntries = null;
                UpgradeFrom = UpgradeAfterRelic ? UpgradeItem : 0;
                QuestionText = UpgradeAfterRelic ? null : Question;
            }

            return true;
        }

        public void AnswerYesNo(bool yes)
        {
            Answers.Add(yes);
            if (!LingeringQuestion)
            {
                QuestionText = null;
            }
        }

        public bool SelectRow(uint item, int amount) => false;
        public void ConfirmDialog() { }
        public void CancelDialog() { }
        public int PausedFor;
        public bool TakeHandIn()
        {
            if (PausedFor > 0)
            {
                PausedFor--;
                return false;
            }

            Holds++;
            return true;
        }

        public void ReleaseHandIn() => Releases++;
        public int Holds, Releases;
        public bool LingeringQuestion;
        public void CloseShop() { }
        public int Row = -1;
        public int MenuRow(uint handler) => handler == 721069 && ListEntries == MainMenu ? Row : -1;
        public uint UpgradeFrom { get; set; }
        public bool Talking { get; set; }
        public bool InCutscene { get; set; }
        public void SkipTalk() { }
        public bool UpgradeAfterRelic;
        public uint UpgradeItem = 7840;
        public int Upgrades;
        public void ConfirmUpgrade()
        {
            Upgrades++;
            UpgradeFrom = 0;
        }
        public void StopTravel() { }
    }

    private static bool Expected(string text) => text.StartsWith("Have ", StringComparison.Ordinal) && text.Contains(Weapon, StringComparison.Ordinal);

    private TalkTrade Talk(FakeNpc npc, Func<bool> received, bool confirms = true) =>
        new(npc, () => now, entry => entry == Main, Weapon, confirms ? Expected : null, received);

    private void Run(TalkTrade trade, long ms)
    {
        for (long end = now + ms; now < end && !trade.Finished; now += 100)
        {
            trade.Update();
        }
    }

    [Theory]
    [InlineData(20, TradeFailure.None)]
    [InlineData(int.MaxValue, TradeFailure.NoHandIn)]
    public void WaitsForAPausedTextAdvanceButNotForever(int updates, TradeFailure failure)
    {
        var npc = new FakeNpc { PausedFor = updates };
        var trade = Talk(npc, () => npc.Answers.Count > 0);
        trade.Start();

        Run(trade, 30_000);

        Assert.Equal((true, failure), (trade.Finished, trade.Failure));
    }

    [Theory]
    [InlineData(true, TradeFailure.None)]
    [InlineData(false, TradeFailure.NoShopRow)]
    public void AWindowAfterTheMenuIsHandledByTheCaller(bool offered, TradeFailure failure)
    {
        var npc = new FakeNpc { MenuOpensWindow = true };
        var steps = 0;
        var trade = new TalkTrade(npc, () => now, entry => entry == Main, string.Empty, null, () => steps >= 2,
            window: () => offered && ++steps > 0 ? null : "Necrologos: Pale Oblation");
        trade.Start();

        Run(trade, 30_000);

        Assert.Equal((true, failure), (trade.Finished, trade.Failure));
        Assert.Equal(offered ? null : "Necrologos: Pale Oblation", trade.Detail);
    }

    [Fact]
    public void PicksTheMenuThenTheRelicAndConfirms()
    {
        var npc = new FakeNpc();
        var trade = Talk(npc, () => done);
        trade.Start();

        Run(trade, 8_000);
        Assert.Equal([Main, $"{Weapon} and Holy Shield Zenith."], npc.Picked);
        Assert.Equal([true], npc.Answers);

        done = true;
        Run(trade, 1_500);
        Assert.True(trade.Finished);
        Assert.Equal(TradeFailure.None, trade.Failure);
    }

    [Fact]
    public void TextAdvanceIsKeptUntilTheNpcStopsTalking()
    {
        var npc = new FakeNpc();
        var trade = Talk(npc, () => done);
        trade.Start();
        Run(trade, 8_000);

        (done, npc.Talking) = (true, true);
        Run(trade, 5_000);
        Assert.Equal(0, npc.Releases);

        npc.Talking = false;
        Run(trade, 1_500);
        Assert.True(trade.Finished);
        Assert.Equal(1, npc.Releases);
    }

    [Fact]
    public void AnUnexpectedQuestionIsLeftAloneAndStops()
    {
        var npc = new FakeNpc { Question = "Abandon your attempt to recreate a Zodiac Weapon?" };
        var trade = Talk(npc, () => false);
        trade.Start();

        Run(trade, 8_000);

        Assert.Equal(TradeFailure.Question, trade.Failure);
        Assert.Empty(npc.Answers);
        Assert.Equal(npc.Holds, npc.Releases);
    }

    [Fact]
    public void AYesNoLingeringAfterYesIsNotAFreshQuestion()
    {
        var npc = new FakeNpc { LingeringQuestion = true };
        var trade = Talk(npc, () => done);
        trade.Start();

        Run(trade, 8_000);
        Assert.False(trade.Finished);
        npc.QuestionText = null;
        Run(trade, 300);
        done = true;
        Run(trade, 1_500);

        Assert.Equal(TradeFailure.None, trade.Failure);
        Assert.Equal([true], npc.Answers);
        Assert.Equal(1, npc.Releases);
    }

    [Fact]
    public void MissingMenuEntryStopsWithoutPickingAnything()
    {
        var npc = new FakeNpc { MainMenu = ["Talk", "Leave"] };
        var trade = Talk(npc, () => false);
        trade.Start();

        Run(trade, 10_000);

        Assert.Equal(TradeFailure.NoMenuEntry, trade.Failure);
        Assert.Empty(npc.Picked);
    }

    [Fact]
    public void MissingRelicInTheListStopsWithoutPicking()
    {
        var npc = new FakeNpc { Relics = ["Nothing."] };
        var trade = Talk(npc, () => false);
        trade.Start();

        Run(trade, 10_000);

        Assert.Equal(TradeFailure.NoShopRow, trade.Failure);
        Assert.Equal([Main], npc.Picked);
        Assert.Empty(npc.Answers);
    }

    [Fact]
    public void SkippedMainMenuGoesStraightToTheRelic()
    {
        var npc = new FakeNpc { SkipMainMenu = true };
        var trade = Talk(npc, () => done);
        trade.Start();

        Run(trade, 8_000);
        done = true;
        Run(trade, 500);

        Assert.Equal(TradeFailure.None, trade.Failure);
        Assert.Equal([$"{Weapon} and Holy Shield Zenith."], npc.Picked);
    }

    [Fact]
    public void MenuStraightToTheHandInNeedsNoRelicList()
    {
        var npc = new FakeNpc { Relics = [], Question = null! };
        var trade = Talk(npc, () => done, confirms: false);
        trade.Start();

        Run(trade, 2_000);
        npc.ListEntries = null;
        npc.QuestionText = null;
        Run(trade, 2_000);
        done = true;
        Run(trade, 500);

        Assert.Equal(TradeFailure.None, trade.Failure);
        Assert.Equal([Main], npc.Picked);
    }

    [Fact]
    public void StepsWithoutAYesNoNeverAnswerOne()
    {
        var npc = new FakeNpc();
        var trade = Talk(npc, () => false, confirms: false);
        trade.Start();

        Run(trade, 8_000);

        Assert.Equal(TradeFailure.Question, trade.Failure);
        Assert.Empty(npc.Answers);
    }

    [Fact]
    public void PicksMenusOneAfterAnother()
    {
        var npc = new FakeNpc();
        var relic = npc.Relics[0];
        var trade = new TalkTrade(npc, () => now, entry => entry == Main || entry == relic, string.Empty, Expected, () => false);
        trade.Start();

        Run(trade, 8_000);
        Assert.Equal([Main, relic], npc.Picked);
        Assert.Equal([true], npc.Answers);
    }

    [Fact]
    public void AnEmptyWeaponNameNeverPicksAnEntry()
    {
        var npc = new FakeNpc();
        var trade = new TalkTrade(npc, () => now, entry => entry == Main, string.Empty, Expected, () => false);
        trade.Start();

        Run(trade, 8_000);
        Assert.Equal([Main], npc.Picked);
        Assert.Equal(TradeFailure.NoShopRow, trade.Failure);
    }

    [Fact]
    public void PicksTheMenuEntryByItsHandlerWhateverItIsCalled()
    {
        var npc = new FakeNpc { Row = 1, UpgradeAfterRelic = true };
        var trade = new TalkTrade(npc, () => now, _ => false, Weapon, null, () => done, upgradeWeapon: 7840, menuHandler: 721069);
        trade.Start();

        Run(trade, 8_000);
        Assert.Equal(Main, npc.Picked[0]);
        Assert.Equal(1, npc.Upgrades);
    }

    [Fact]
    public void LeavesAnUpgradeWindowForAnotherWeaponAlone()
    {
        var npc = new FakeNpc { UpgradeAfterRelic = true, UpgradeItem = 7841 };
        var trade = new TalkTrade(npc, () => now, entry => entry == Main, Weapon, null, () => done, upgradeWeapon: 7840);
        trade.Start();

        Run(trade, 8_000);
        Assert.Equal(0, npc.Upgrades);
    }

    [Fact]
    public void AQuestionAskedAgainAfterTheItemArrivedIsLeftAlone()
    {
        var npc = new FakeNpc();
        var trade = Talk(npc, () => npc.Answers.Count > 0);
        trade.Start();
        Run(trade, 3_000);
        npc.QuestionText = npc.Question;
        Run(trade, 30_000);

        Assert.Equal((1, true, TradeFailure.None), (npc.Answers.Count, trade.Finished, trade.Failure));
    }

    [Fact]
    public void RecreatesAZodiacWeaponThroughItsLongScene()
    {
        const string line = "Excalibur (Curtana Nexus) and Aegis Shield (Holy Shield Nexus).";
        var npc = new FakeNpc { UpgradeAfterRelic = true, Relics = ["Ragnarok (Bravura Nexus).", line, "Nothing."] };
        var received = false;
        var trade = new TalkTrade(npc, () => now, entry => entry == Main, "Vorpal", null,
            () => received, upgradeWeapon: npc.UpgradeItem, weaponLine: line, isSceneQuestion: question => question is "Do you wish to proceed?" or "1.4%. Are you certain?");
        trade.Start();
        Run(trade, 10_000);
        Assert.Equal([Main, line], npc.Picked);
        Assert.Equal(1, npc.Upgrades);

        npc.InCutscene = true;
        Run(trade, 120_000);
        npc.QuestionText = "Do you wish to proceed?";
        npc.LingeringQuestion = true;
        Run(trade, 1_000);
        npc.QuestionText = "1.4%. Are you certain?";
        received = true;
        Run(trade, 30_000);
        Assert.Equal((2, false, 0), (npc.Answers.Count, trade.Finished, npc.Releases));

        (npc.QuestionText, npc.InCutscene) = (null, false);
        Run(trade, 2_000);
        Assert.Equal((true, TradeFailure.None, 1), (trade.Finished, trade.Failure, npc.Releases));
    }

    [Fact]
    public void ConfirmsTheUpgradeWindowOnlyAfterPickingTheWeapon()
    {
        var npc = new FakeNpc { UpgradeAfterRelic = true };
        var trade = new TalkTrade(npc, () => now, entry => entry == Main, Weapon, null, () => done, upgradeWeapon: 7840);
        trade.Start();

        Run(trade, 8_000);
        Assert.Equal(1, npc.Upgrades);
        Assert.Empty(npc.Answers);

        done = true;
        Run(trade, 500);
        Assert.Equal(TradeFailure.None, trade.Failure);
    }
}
