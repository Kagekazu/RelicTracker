using Genesis;

namespace RelicTracker;

public sealed class RunnerWindow(PluginUI ui) : ThemedWindow("Reliquary###ReliquaryRunner", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse)
{
    protected override void DrawContent() => ui.DrawRunnerWindow();

    public override void PreDraw()
    {
        base.PreDraw();
        // Dalamud leaves the frame padding out when it puts its menu button next to the X, so the two overlap.
        var style = ImGui.GetStyle();
        ImGui.PushStyleVar(ImGuiStyleVar.ItemInnerSpacing, style.ItemInnerSpacing with { X = style.ItemInnerSpacing.X + style.FramePadding.X });
    }

    public override void PostDraw()
    {
        ImGui.PopStyleVar();
        base.PostDraw();
    }

    public override void OnClose() => ui.OnRunnerWindowClosed();
}
