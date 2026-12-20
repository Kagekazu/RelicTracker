using Genesis;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Setup;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const string ZodiacLine = "A Relic Reborn", AnimaLine = "Anima Weapons", EurekaLine = "Eureka Weapons", ResistanceLine = "Resistance Weapons",
        MandervilleLine = "Manderville Weapons", PhantomLine = "Phantom Weapons", LucisLine = "Lucis Tools", SkysteelLine = "Skysteel Tools",
        ResplendentLine = "Resplendent Tools", SplendorousLine = "Splendorous Tools";

    private sealed record Helper(
        string Name, string UsedFor, string? Setup, bool Installed, bool Enabled, bool Ready, string? BusyLabel, string[]? Lines)
    {
        public bool Needed { get; init; }
    }

    private List<Helper>? helperCache;
    private long helperCacheTick;

    private List<Helper> GetHelpers()
    {
        var now = Environment.TickCount64;
        if (helperCache is not null && now - helperCacheTick < 2_000)
        {
            return helperCache;
        }

        static string Wait(string name) => Loc.Format(SetupStrings.WaitForPluginToFinishLoadingOrUpdate, name);
        var artisanReady = ArtisanIpc.SupportsRelicToolLists;
        var knightshopperReady = KnightshopperIpc.IsReady;
        var gatherChillReady = GatherChillIpc.IsReady;
        List<Helper> helpers =
        [
            new("MogVault", SetupStrings.MogVaultCountsRelicsAndMaterials, Wait("MogVault"),
                MogVaultIpc.IsInstalled, MogVaultIpc.IsEnabled, MogVaultIpc.IsReady, null, null),
            new("Knightshopper", SetupStrings.SaveKnightshopperListOrBuyMaterials, Wait("Knightshopper"),
                KnightshopperIpc.IsInstalled, KnightshopperIpc.IsEnabled, knightshopperReady,
                knightshopperReady && KnightshopperIpc.IsBusy() ? SetupStrings.Shopping : null,
                [ZodiacLine, AnimaLine, ResistanceLine, MandervilleLine, PhantomLine, LucisLine, SkysteelLine, ResplendentLine, SplendorousLine]),
            new("Artisan", SetupStrings.CraftsRelicWeaponTurnIns, SetupStrings.UpdateArtisanForRelicLists,
                ArtisanIpc.IsInstalled, ArtisanIpc.IsEnabled, artisanReady, artisanReady && ArtisanIpc.IsBusy() ? SetupStrings.Crafting : null,
                [ZodiacLine, PhantomLine, LucisLine, SkysteelLine, ResplendentLine, SplendorousLine]),
            new("WahTools", SetupStrings.WahToolsCatchesFish, Wait("WahTools"),
                IpcGate.IsInstalled("WahTools"), WahToolsIpc.IsEnabled, WahToolsIpc.IsReady, null, [ZodiacLine, LucisLine, SkysteelLine]),
            new("Questionable", SetupStrings.QuestionableRunsRelicQuests, Wait("Questionable"),
                IpcGate.IsInstalled("Questionable"), QuestionableIpc.IsEnabled, QuestionableIpc.IsReady, null,
                [ZodiacLine, AnimaLine, ResistanceLine, MandervilleLine, PhantomLine, ResplendentLine, SplendorousLine, CosmicLine]),
            new("MappingTheRealm", SetupStrings.MappingTheRealmWalksToNpcs, Wait("MappingTheRealm"),
                IpcGate.IsInstalled("MappingTheRealm"), MappingTheRealmIpc.IsEnabled, MappingTheRealmIpc.IsReady, null,
                [ZodiacLine, AnimaLine, EurekaLine, PhantomLine, LucisLine, SkysteelLine, ResplendentLine, SplendorousLine, CosmicLine]),
            new("TextAdvance", SetupStrings.TextAdvanceFillsHandIns, null,
                IpcGate.IsInstalled("TextAdvance"), TextAdvanceIpc.IsEnabled, TextAdvanceIpc.IsEnabled, null,
                [ZodiacLine, EurekaLine, PhantomLine, LucisLine, SkysteelLine, ResplendentLine, SplendorousLine]),
            new("Boss Mod", SetupStrings.BossModFightsFates, Wait("Boss Mod"),
                IpcGate.IsInstalled("BossMod"), BossModIpc.IsEnabled, BossModIpc.IsReady, null, [ZodiacLine, AnimaLine]),
            new("AutoDuty", SetupStrings.AutoDutyRunsBookDungeons, Wait("AutoDuty"),
                IpcGate.IsInstalled("AutoDuty"), AutoDutyIpc.IsEnabled, AutoDutyIpc.IsReady, null,
                [ZodiacLine, AnimaLine, ResistanceLine, MandervilleLine, PhantomLine]),
            new("BOCCHI", SetupStrings.BocchiFarmsOccultCrescent, Wait("BOCCHI"),
                IpcGate.IsInstalled("BOCCHI"), BocchiIpc.IsEnabled, BocchiIpc.IsReady, null, [PhantomLine]),
            new("Ice's Cosmic Exploration", SetupStrings.IceRunsCosmicTools, Wait("Ice's Cosmic Exploration"),
                IpcGate.IsInstalled("ICE"), IceIpc.IsEnabled, IceIpc.IsReady, null, [CosmicLine]),
        ];

        // Gather & Chill isn't released yet: only list it for people who have a build installed.
        if (GatherChillIpc.IsInstalled)
        {
            helpers.Insert(3, new("Gather & Chill", SetupStrings.GatherMaterialsOrSaveGatherList, Wait("Gather & Chill"),
                true, GatherChillIpc.IsEnabled, gatherChillReady, gatherChillReady && GatherChillIpc.IsBusy() ? SetupStrings.Gathering : null,
                [LucisLine, SkysteelLine, SplendorousLine]));
        }

        var started = GetStatuses().Where(status => status.StepsDone > 0 && status.JobsComplete < status.Line.Jobs)
            .Select(status => status.Line.CollectType).ToHashSet(StringComparer.Ordinal);
        helperCache = [.. helpers.Select(helper => helper with
        {
            Needed = !helper.Ready && started.Count > 0 && (helper.Lines is null || helper.Lines.Any(started.Contains)),
        })];
        helperCacheTick = now;
        return helperCache;
    }

    private int HelpersToSetUp() => GetHelpers().Count(helper => helper.Needed);

    private bool showHelpers;

    private void OpenHelpers()
    {
        showHelpers = true;
        OpenSetup();
    }

    private void DrawHelpers()
    {
        if (showHelpers)
        {
            ImGui.SetScrollHereY(0f);
        }

        var helpers = GetHelpers();
        using var card = Widgets.Card(SetupStrings.HelpersTab);
        foreach (var helper in helpers.Where(helper => helper.Needed))
        {
            DrawHelperRow(helper);
            if (HelperState(helper).Recovery is { } recovery)
            {
                DrawWrapped(MutedColor, recovery);
            }
        }

        if (showHelpers)
        {
            ImGui.SetNextItemOpen(true);
            showHelpers = false;
        }

        using var list = ImRaii.TreeNode(Loc.Format(SetupStrings.HelpersReady, helpers.Count(helper => helper.Ready), helpers.Count) + "###all_helpers");
        if (!list)
        {
            return;
        }

        DrawWrapped(MutedColor, SetupStrings.HelpersIntro);
        foreach (var helper in helpers)
        {
            DrawHelperRow(helper);
        }
    }

    private static void DrawHelperRow(Helper helper)
    {
        var (label, recovery) = HelperState(helper);
        var usedBy = helper.Lines is null ? SetupStrings.EveryRelic : string.Join(", ", helper.Lines.Select(line => GameText.Name(line)));
        Widgets.SettingRow(helper.Name, new(Widgets.ChipWidth(label), ImGui.GetFrameHeight()),
            () => DrawStatusChip(label, helper.Ready ? StatusChipKind.Ok : helper.Needed ? StatusChipKind.Warn : StatusChipKind.Muted),
            string.Join("\n\n", new[] { helper.UsedFor, $"{SetupStrings.HelperColumnUsedBy}: {usedBy}", recovery }.OfType<string>()));
    }

    private static (string Label, string? Recovery) HelperState(Helper helper) => (helper.Installed, helper.Enabled, helper.Ready) switch
    {
        (false, _, _) => (SetupStrings.NotInstalled, Loc.Format(SetupStrings.InstallPluginInXlplugins, helper.Name)),
        (_, false, _) => (SetupStrings.Disabled, Loc.Format(SetupStrings.EnablePluginInXlplugins, helper.Name)),
        (_, _, false) => (SetupStrings.NotReady, helper.Setup),
        _ => (helper.BusyLabel ?? SetupStrings.Ready, null),
    };
}
