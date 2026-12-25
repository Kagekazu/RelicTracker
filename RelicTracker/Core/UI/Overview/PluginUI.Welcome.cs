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
        Widgets.TextWrapped(OverviewStrings.WelcomeIntro, MutedColor);
        ImGui.Spacing();
        foreach (var step in new[] { OverviewStrings.WelcomeStepPick, OverviewStrings.WelcomeStepRead, OverviewStrings.WelcomeStepRun })
        {
            Widgets.TextWrapped(step, Theme.Colors.Text);
        }

        ImGui.Spacing();
        using var card = Widgets.Card(OverviewStrings.WelcomeBeforeYouStart);
        Widgets.TextWrapped(MogVaultIpc.IsReady ? OverviewStrings.WelcomeMogVaultReady : OverviewStrings.WelcomeMogVaultMissing, MogVaultIpc.IsReady ? Theme.Colors.Text : WarningColor);
        var helpers = GetHelpers();
        Widgets.TextWrapped(Loc.Format(OverviewStrings.WelcomeHelpers, helpers.Count(helper => helper.Ready), helpers.Count), Theme.Colors.Text);
        if (ImGui.Button(OverviewStrings.OpenHelpers + "##welcome_helpers"))
        {
            OpenHelpers();
        }

        if (config.CollectCharacterId == 0)
        {
            Widgets.TextWrapped(OverviewStrings.WelcomeCollect, MutedColor);
        }
    }
}
