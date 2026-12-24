using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Genesis;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Overview;
using RelicTracker.Resources.Setup;
using RelicTracker.Resources.Shared;
using System.Numerics;
using static ECommons.GenericHelpers;
namespace RelicTracker;

public sealed partial class PluginUI : ThemedWindow
{
    private const string WindowId = "Reliquary";

    private static Vector4 HeaderColor => Theme.Colors.Accent.Heading;
    private static Vector4 MutedColor => Theme.Colors.Muted;
    private static Vector4 AccentColor => Theme.Colors.Accent.Main;
    private static Vector4 WarningColor => Theme.Warning;
    private static Vector4 BadColor => Theme.Danger;

    private readonly RelicCatalog catalog;

    private readonly Configuration config;
    private readonly RelicDataService data;
    private readonly FfxivCollectService ffxivCollect;

    private bool trackerTabVisible;
    private enum Page { Collection, Upgrade, Overview, Materials, Setup }
    private Page page;
    private Page pageBeforeSetup;
    private Page? drawnTab;

    public RunnerWindow RunnerWindow { get; }

    public PluginUI(Configuration config, RelicDataService data, RelicCatalog catalog, FfxivCollectService ffxivCollect)
        : base($"Reliquary###{WindowId}")
    {
        this.config = config;
        this.data = data;
        this.catalog = catalog;
        this.ffxivCollect = ffxivCollect;
        RunnerWindow = new(this);
        MappingTheRealmIpc.TeleportPause = TeleportPause;
        Theme.Choice = config.SelectedTheme ?? (config.UseDalamudTheme ? ThemeChoice.Dalamud : ThemeChoice.Kage);

        SizeCondition = ImGuiCond.FirstUseEver;
        Size = new Vector2(880, 720);
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(640, 420),
            MaximumSize = new Vector2(4000, 3000),
        };

        TitleBarButtons.Add(new()
        {
            Icon = FontAwesomeIcon.Heart,
            ShowTooltip = () => ImGui.SetTooltip(SharedStrings.KoFiTooltip),
            Click = _ => ShellStart("https://ko-fi.com/kagekazu")
        });
        TitleBarButtons.Add(new()
        {
            Icon = FontAwesomeIcon.Cog,
            ShowTooltip = () => ImGui.SetTooltip(page == Page.Setup ? SharedStrings.CloseSetup : SharedStrings.Setup),
            Click = _ => ToggleSetup()
        });
    }

    public override void OnClose()
    {
        config.PersistIfDirty();
        base.OnClose();
    }

    protected override void DrawContent()
    {
        FlushInventoryCountInvalidation();
        FollowPlayerJob();
        trackerTabVisible = false;
        if (page == Page.Setup)
        {
            DrawSetupHeader();
        }
        else
        {
            DrawTabs();
        }

        switch (page)
        {
            case Page.Collection:
            case Page.Upgrade:
                DrawRelicsTab();
                break;
            case Page.Overview:
                DrawOverviewTab();
                break;
            case Page.Materials:
                if (MogVaultIpc.IsReady)
                    DrawTrackerTab();
                else
                    DrawMogVaultBlocker();
                break;
            case Page.Setup:
                DrawDisplaySettings();
                break;
        }

        DrawTitleBarVersion(
            TitleBarButtons.Count,
            AllowPinning || AllowClickthrough);
    }

    private void DrawTabs()
    {
        var group = page == Page.Upgrade ? Page.Collection : page;
        var forced = drawnTab != group;
        var setUp = HelpersToSetUp();
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.CellPadding, Vector2.Zero);
        using var table = ImRaii.Table("##tabs_and_themes", 2, ImGuiTableFlags.NoSavedSettings);
        if (!table)
        {
            return;
        }

        ImGui.TableSetupColumn("##tabs", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("##themes", ImGuiTableColumnFlags.WidthFixed, Widgets.ThemeDotsWidth);
        ImGui.TableNextColumn();
        if (!ImGui.BeginTabBar("##reliquary_tabs"))
        {
            return;
        }

        DrawTab(SharedStrings.CollectionTab + "###tab_relics", Page.Collection, group, forced);
        DrawTab(OverviewStrings.OverviewTab + "###tab_overview", Page.Overview, group, forced);
        DrawTab(SharedStrings.Materials + "###tab_materials", Page.Materials, group, forced);
        if (setUp > 0)
        {
            using var color = ImRaii.PushColor(ImGuiCol.Text, WarningColor);
            if (ImGui.TabItemButton(Loc.Format(SharedStrings.HelpersToSetUp, setUp) + "###tab_helpers", ImGuiTabItemFlags.Trailing))
            {
                OpenHelpers();
            }
        }

        if (stepRunner.Key is not null && !RunnerWindow.IsOpen
            && ImGui.TabItemButton((stepRunner.IsRunning ? SharedStrings.RunnerRunning : SharedStrings.RunnerResult) + "###tab_runner", ImGuiTabItemFlags.Trailing))
        {
            RunnerWindow.IsOpen = true;
        }

        ImGui.EndTabBar();
        drawnTab = page == Page.Upgrade ? Page.Collection : page;
        ImGui.TableNextColumn();
        DrawThemeDots();
    }

    private void DrawSetupHeader()
    {
        var start = ImGui.GetCursorPos();
        ImGui.SetCursorPos(start + new Vector2(Widgets.Available - Widgets.ThemeDotsWidth, 5f * ImGuiHelpers.GlobalScale));
        DrawThemeDots();
        ImGui.SetCursorPos(start);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(HeaderColor, SharedStrings.Setup);
    }

    private void DrawThemeDots()
    {
        if (Widgets.ThemeDots(choice => choice == ThemeChoice.Dalamud ? SharedStrings.DalamudThemeTooltip : Loc.Format(SharedStrings.ThemeTooltip, choice)))
        {
            config.SelectedTheme = Theme.Choice;
            config.OnSettingChanged();
        }
    }

    private void DrawTab(string label, Page destination, Page group, bool forced)
    {
        var flags = forced && group == destination ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        if (!ImGui.BeginTabItem(label, flags))
        {
            return;
        }

        Widgets.TabUnderline();

        if (!forced && group != destination)
        {
            page = destination;
        }

        ImGui.EndTabItem();
    }

    public void OpenSetup()
    {
        if (page != Page.Setup)
        {
            ToggleSetup();
        }

        IsOpen = true;
    }

    private void ToggleSetup()
    {
        if (page == Page.Setup)
        {
            page = pageBeforeSetup;
            return;
        }

        pageBeforeSetup = page;
        page = Page.Setup;
    }
}
