using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Overview;
using RelicTracker.Resources.Setup;
using RelicTracker.Resources.Shared;
using System.Numerics;
using static ECommons.GenericHelpers;
namespace RelicTracker;

public sealed partial class PluginUI : Window
{
    // Not the old plugin's "RelicTracker": with both loaded they would draw into one window.
    private const string WindowId = "Reliquary";
    private const string OldPlugin = "RelicTracker";
    private const long OldPluginCheckMs = 5_000;

    private static readonly Vector4 HeaderColor = new(0.85f, 0.72f, 0.35f, 1f);
    private static readonly Vector4 MutedColor = new(0.65f, 0.65f, 0.65f, 1f);
    private static readonly Vector4 WarningColor = new(0.95f, 0.75f, 0.35f, 1f);
    private static readonly Vector4 GoodColor = new(0.45f, 0.9f, 0.55f, 1f);
    private static readonly Vector4 BadColor = new(0.95f, 0.45f, 0.45f, 1f);

    // Progress fill (green once complete) and "still short" amounts: calm colours for normal state,
    // so yellow/red keep meaning a real problem.
    private static readonly Vector4 ProgressColor = new(0.38f, 0.66f, 0.88f, 1f);
    private static readonly Vector4 ShortColor = new(0.9f, 0.68f, 0.45f, 1f);
    private readonly RelicCatalog catalog;

    private readonly Configuration config;
    private readonly RelicDataService data;
    private readonly FfxivCollectService ffxivCollect;

    private bool trackerTabVisible;
    private enum Page { Collection, Upgrade, Overview, Materials, Helpers, Setup }
    private Page page;
    private Page pageBeforeSetup;
    private Page? drawnTab;
    private bool oldPluginLoaded;
    private long oldPluginCheckedAt = -OldPluginCheckMs;

    public RunnerWindow RunnerWindow { get; }

    public PluginUI(Configuration config, RelicDataService data, RelicCatalog catalog, FfxivCollectService ffxivCollect)
        : base($"Reliquary###{WindowId}")
    {
        this.config = config;
        this.data = data;
        this.catalog = catalog;
        this.ffxivCollect = ffxivCollect;
        RunnerWindow = new(this);

        SizeCondition = ImGuiCond.FirstUseEver;
        Size = new Vector2(880, 640);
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

    public override void PreDraw() => RelicTheme.Push();

    public override void PostDraw() => RelicTheme.Pop();

    public override void OnClose()
    {
        page = Page.Collection;
        inspectedTier = null;
        armorSelection = null;
        config.PersistIfDirty();
        base.OnClose();
    }

    public override void Draw()
    {
        FlushInventoryCountInvalidation();
        trackerTabVisible = false;
        DrawOldPluginWarning();
        if (page != Page.Setup)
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
            case Page.Helpers:
                DrawHelpersTab();
                break;
            case Page.Materials:
                if (MogVaultIpc.IsReady)
                    DrawTrackerTab();
                else
                    DrawMogVaultBlocker();
                break;
            case Page.Setup:
                DrawSettingsTab();
                break;
        }

        DrawTitleBarVersion(
            TitleBarButtons.Count,
            AllowPinning || AllowClickthrough);
    }

    private void DrawOldPluginWarning()
    {
        var now = Environment.TickCount64;
        if (now - oldPluginCheckedAt >= OldPluginCheckMs)
        {
            oldPluginCheckedAt = now;
            oldPluginLoaded = Svc.PluginInterface.InstalledPlugins.Any(plugin => plugin.InternalName == OldPlugin && plugin.IsLoaded);
        }

        if (oldPluginLoaded)
        {
            DrawWrapped(WarningColor, SharedStrings.OldPluginStillOn);
        }
    }

    // `page` is the source of truth; a page change from code (context menu, links) selects its tab.
    private void DrawTabs()
    {
        var group = page == Page.Upgrade ? Page.Collection : page;
        var forced = drawnTab != group;
        var setUp = HelpersToSetUp();
        if (!ImGui.BeginTabBar("##reliquary_tabs"))
        {
            return;
        }

        DrawTab(SharedStrings.CollectionTab + "###tab_relics", Page.Collection, group, forced);
        DrawTab(OverviewStrings.OverviewTab + "###tab_overview", Page.Overview, group, forced);
        DrawTab(SharedStrings.Materials + "###tab_materials", Page.Materials, group, forced);
        DrawTab((setUp > 0 ? Loc.Format(SharedStrings.HelpersToSetUp, setUp) : SetupStrings.HelpersTab) + "###tab_helpers", Page.Helpers, group, forced);
        if (stepRunner.Key is not null && !RunnerWindow.IsOpen
            && ImGui.TabItemButton((stepRunner.IsRunning ? SharedStrings.RunnerRunning : SharedStrings.RunnerResult) + "###tab_runner", ImGuiTabItemFlags.Trailing))
        {
            RunnerWindow.IsOpen = true;
        }

        ImGui.EndTabBar();
        drawnTab = page == Page.Upgrade ? Page.Collection : page;
    }

    private void DrawTab(string label, Page destination, Page group, bool forced)
    {
        var flags = forced && group == destination ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        if (!ImGui.BeginTabItem(label, flags))
        {
            return;
        }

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
