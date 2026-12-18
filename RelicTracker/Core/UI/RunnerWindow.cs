using Genesis;

namespace RelicTracker;

public sealed class RunnerWindow(PluginUI ui) : ThemedWindow("Reliquary###ReliquaryRunner", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse)
{
    protected override void DrawContent() => ui.DrawRunnerWindow();

    public override void OnClose() => ui.OnRunnerWindowClosed();
}
