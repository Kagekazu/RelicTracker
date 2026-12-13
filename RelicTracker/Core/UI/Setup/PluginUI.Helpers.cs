using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Setup;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const string ZodiacLine = "A Relic Reborn", AnimaLine = "Anima Weapons", EurekaLine = "Eureka Weapons", ResistanceLine = "Resistance Weapons",
        MandervilleLine = "Manderville Weapons", PhantomLine = "Phantom Weapons", LucisLine = "Lucis Tools", SkysteelLine = "Skysteel Tools",
        ResplendentLine = "Resplendent Tools", SplendorousLine = "Splendorous Tools";

    private enum HelperGroup { Counting, BuyingCrafting, GatheringFishing, QuestsTravel, CombatDuties }

    // Lines = the relics Reliquary uses the helper for; null = every relic.
    private sealed record Helper(
        string Name, HelperGroup Group, string UsedFor, string? Setup, bool Installed, bool Enabled, bool Ready, string? BusyLabel, string[]? Lines)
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
            new("MogVault", HelperGroup.Counting, SetupStrings.MogVaultCountsRelicsAndMaterials, Wait("MogVault"),
                MogVaultIpc.IsInstalled, MogVaultIpc.IsEnabled, MogVaultIpc.IsReady, null, null),
            new("Knightshopper", HelperGroup.BuyingCrafting, SetupStrings.SaveKnightshopperListOrBuyMaterials, Wait("Knightshopper"),
                KnightshopperIpc.IsInstalled, KnightshopperIpc.IsEnabled, knightshopperReady,
                knightshopperReady && KnightshopperIpc.IsBusy() ? SetupStrings.Shopping : null,
                [ZodiacLine, AnimaLine, ResistanceLine, MandervilleLine, PhantomLine, LucisLine, SkysteelLine, ResplendentLine, SplendorousLine]),
            new("Artisan", HelperGroup.BuyingCrafting, SetupStrings.CraftsRelicWeaponTurnIns, SetupStrings.UpdateArtisanForRelicLists,
                ArtisanIpc.IsInstalled, ArtisanIpc.IsEnabled, artisanReady, artisanReady && ArtisanIpc.IsBusy() ? SetupStrings.Crafting : null,
                [ZodiacLine, PhantomLine, LucisLine, SkysteelLine, ResplendentLine, SplendorousLine]),
            new("WahTools", HelperGroup.GatheringFishing, SetupStrings.WahToolsCatchesFish, Wait("WahTools"),
                IpcGate.IsInstalled("WahTools"), WahToolsIpc.IsEnabled, WahToolsIpc.IsReady, null, [ZodiacLine, LucisLine, SkysteelLine]),
            new("Questionable", HelperGroup.QuestsTravel, SetupStrings.QuestionableRunsRelicQuests, Wait("Questionable"),
                IpcGate.IsInstalled("Questionable"), QuestionableIpc.IsEnabled, QuestionableIpc.IsReady, null,
                [ZodiacLine, AnimaLine, ResistanceLine, MandervilleLine, PhantomLine, ResplendentLine, SplendorousLine, CosmicLine]),
            new("MappingTheRealm", HelperGroup.QuestsTravel, SetupStrings.MappingTheRealmWalksToNpcs, Wait("MappingTheRealm"),
                IpcGate.IsInstalled("MappingTheRealm"), MappingTheRealmIpc.IsEnabled, MappingTheRealmIpc.IsReady, null,
                [ZodiacLine, AnimaLine, EurekaLine, PhantomLine, LucisLine, SkysteelLine, ResplendentLine, SplendorousLine, CosmicLine]),
            new("TextAdvance", HelperGroup.QuestsTravel, SetupStrings.TextAdvanceFillsHandIns, null,
                IpcGate.IsInstalled("TextAdvance"), TextAdvanceIpc.IsEnabled, TextAdvanceIpc.IsEnabled, null,
                [ZodiacLine, EurekaLine, PhantomLine, LucisLine, SkysteelLine, ResplendentLine, SplendorousLine]),
            new("Boss Mod", HelperGroup.CombatDuties, SetupStrings.BossModFightsFates, Wait("Boss Mod"),
                IpcGate.IsInstalled("BossMod"), BossModIpc.IsEnabled, BossModIpc.IsReady, null, [ZodiacLine, AnimaLine]),
            new("AutoDuty", HelperGroup.CombatDuties, SetupStrings.AutoDutyRunsBookDungeons, Wait("AutoDuty"),
                IpcGate.IsInstalled("AutoDuty"), AutoDutyIpc.IsEnabled, AutoDutyIpc.IsReady, null,
                [ZodiacLine, AnimaLine, ResistanceLine, MandervilleLine, PhantomLine]),
            new("BOCCHI", HelperGroup.CombatDuties, SetupStrings.BocchiFarmsOccultCrescent, Wait("BOCCHI"),
                IpcGate.IsInstalled("BOCCHI"), BocchiIpc.IsEnabled, BocchiIpc.IsReady, null, [PhantomLine]),
            new("Ice's Cosmic Exploration", HelperGroup.CombatDuties, SetupStrings.IceRunsCosmicTools, Wait("Ice's Cosmic Exploration"),
                IpcGate.IsInstalled("ICE"), IceIpc.IsEnabled, IceIpc.IsReady, null, [CosmicLine]),
        ];

        // Gather & Chill isn't released yet: only list it for people who have a build installed.
        if (GatherChillIpc.IsInstalled)
        {
            helpers.Insert(3, new("Gather & Chill", HelperGroup.GatheringFishing, SetupStrings.GatherMaterialsOrSaveGatherList, Wait("Gather & Chill"),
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

    private void OpenHelpers()
    {
        page = Page.Helpers;
        IsOpen = true;
    }

    private void DrawHelpersTab()
    {
        var helpers = GetHelpers();
        DrawWrapped(MutedColor, SetupStrings.HelpersIntro);
        DrawStatusChip(Loc.Format(SetupStrings.HelpersReady, helpers.Count(helper => helper.Ready), helpers.Count), StatusChipKind.Ok);
        if (helpers.Count(helper => helper.Needed) is var needed and > 0)
        {
            ImGui.SameLine();
            DrawStatusChip(Loc.Format(SetupStrings.HelpersNeeded, needed), StatusChipKind.Warn);
        }

        ImGui.Spacing();
        using (var table = ImRaii.Table("##helpers", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
        {
            if (table)
            {
                ImGui.TableSetupColumn(SetupStrings.HelperColumnPlugin, ImGuiTableColumnFlags.WidthStretch, 1.1f);
                ImGui.TableSetupColumn(SetupStrings.HelperColumnDoes, ImGuiTableColumnFlags.WidthStretch, 2f);
                ImGui.TableSetupColumn(SetupStrings.HelperColumnUsedBy, ImGuiTableColumnFlags.WidthStretch, 1.6f);
                ImGui.TableSetupColumn(SetupStrings.HelperColumnStatus, ImGuiTableColumnFlags.WidthStretch, 1.6f);
                ImGui.TableHeadersRow();
                foreach (var group in Enum.GetValues<HelperGroup>())
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextColored(HeaderColor, HelperGroupName(group));
                    foreach (var helper in helpers.Where(helper => helper.Group == group))
                    {
                        DrawHelperRow(helper);
                    }
                }
            }
        }

        ImGui.Spacing();
        DrawCollectSettings();
    }

    private void DrawHelperRow(Helper helper)
    {
        using var id = ImRaii.PushId(helper.Name);
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextWrapped(helper.Name);
        ImGui.TableNextColumn();
        ImGui.TextWrapped(helper.UsedFor);
        ImGui.TableNextColumn();
        DrawWrapped(MutedColor, helper.Lines is null ? SetupStrings.EveryRelic : string.Join(", ", helper.Lines.Select(line => GameText.Name(line))));
        ImGui.TableNextColumn();
        var (label, recovery) = (helper.Installed, helper.Enabled, helper.Ready) switch
        {
            (false, _, _) => (SetupStrings.NotInstalled, Loc.Format(SetupStrings.InstallPluginInXlplugins, helper.Name)),
            (_, false, _) => (SetupStrings.Disabled, Loc.Format(SetupStrings.EnablePluginInXlplugins, helper.Name)),
            (_, _, false) => (SetupStrings.NotReady, helper.Setup),
            _ => (helper.BusyLabel ?? SetupStrings.Ready, null),
        };
        DrawStatusChip(label, helper.Ready ? StatusChipKind.Ok : helper.Needed ? StatusChipKind.Warn : StatusChipKind.Muted);
        if (helper.Needed)
        {
            DrawWrapped(WarningColor, SetupStrings.HelperNeededByStartedRelic);
        }

        if (recovery is not null)
        {
            DrawWrapped(MutedColor, recovery);
        }
    }

    private static string HelperGroupName(HelperGroup group) => group switch
    {
        HelperGroup.Counting => SetupStrings.HelperGroupCounting,
        HelperGroup.BuyingCrafting => SetupStrings.HelperGroupBuyingCrafting,
        HelperGroup.GatheringFishing => SetupStrings.HelperGroupGatheringFishing,
        HelperGroup.QuestsTravel => SetupStrings.HelperGroupQuestsTravel,
        _ => SetupStrings.HelperGroupCombatDuties,
    };
}
