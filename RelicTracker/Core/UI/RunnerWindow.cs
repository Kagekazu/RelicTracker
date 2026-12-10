using Dalamud.Interface.Windowing;

namespace RelicTracker;

public sealed class RunnerWindow(PluginUI ui) : Window("Reliquary###ReliquaryRunner", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse)
{
    public override void PreDraw() => RelicTheme.Push();

    public override void PostDraw() => RelicTheme.Pop();

    public override void Draw() => ui.DrawRunnerWindow();

    public override void OnClose() => ui.OnRunnerWindowClosed();
}
