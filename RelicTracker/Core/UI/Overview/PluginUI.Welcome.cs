using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Overview;

namespace RelicTracker;

public sealed partial class PluginUI
{
    // Shown until a relic is picked for the first time.
    private void DrawWelcome()
    {
        ImGui.TextColored(HeaderColor, OverviewStrings.WelcomeTitle);
        ImGui.Spacing();
        DrawWrapped(RelicTheme.Ivory, OverviewStrings.WelcomeIntro);
        ImGui.Spacing();
        foreach (var step in new[] { OverviewStrings.WelcomeStepPick, OverviewStrings.WelcomeStepRead, OverviewStrings.WelcomeStepRun })
        {
            DrawWrapped(RelicTheme.GoldBright, step);
        }

        ImGui.Spacing();
        BeginPanel("welcome_checks");
        ImGui.TextColored(HeaderColor, OverviewStrings.WelcomeBeforeYouStart);
        DrawWrapped(MogVaultIpc.IsReady ? GoodColor : WarningColor,
            MogVaultIpc.IsReady ? OverviewStrings.WelcomeMogVaultReady : OverviewStrings.WelcomeMogVaultMissing);
        var helpers = GetHelpers();
        DrawWrapped(RelicTheme.Ivory, Loc.Format(OverviewStrings.WelcomeHelpers, helpers.Count(helper => helper.Ready), helpers.Count));
        if (ImGui.Button(OverviewStrings.OpenHelpers + "##welcome_helpers"))
        {
            OpenHelpers();
        }

        if (config.CollectCharacterId == 0)
        {
            DrawWrapped(MutedColor, OverviewStrings.WelcomeCollect);
        }

        EndPanel();
    }
}
