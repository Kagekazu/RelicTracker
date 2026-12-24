using Genesis;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Overview;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private void DrawWelcome()
    {
        ImGui.TextColored(HeaderColor, OverviewStrings.WelcomeTitle);
        ImGui.Spacing();
        DrawWrapped(MutedColor, OverviewStrings.WelcomeIntro);
        ImGui.Spacing();
        foreach (var step in new[] { OverviewStrings.WelcomeStepPick, OverviewStrings.WelcomeStepRead, OverviewStrings.WelcomeStepRun })
        {
            DrawWrapped(Theme.Colors.Text, step);
        }

        ImGui.Spacing();
        using var card = Widgets.Card(OverviewStrings.WelcomeBeforeYouStart);
        DrawWrapped(MogVaultIpc.IsReady ? Theme.Colors.Text : WarningColor,
            MogVaultIpc.IsReady ? OverviewStrings.WelcomeMogVaultReady : OverviewStrings.WelcomeMogVaultMissing);
        var helpers = GetHelpers();
        DrawWrapped(Theme.Colors.Text, Loc.Format(OverviewStrings.WelcomeHelpers, helpers.Count(helper => helper.Ready), helpers.Count));
        if (ImGui.Button(OverviewStrings.OpenHelpers + "##welcome_helpers"))
        {
            OpenHelpers();
        }

        if (config.CollectCharacterId == 0)
        {
            DrawWrapped(MutedColor, OverviewStrings.WelcomeCollect);
        }
    }
}
