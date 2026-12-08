using Dalamud.Plugin.Services;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private readonly StepRunner stepRunner = new(() => Environment.TickCount64);

    public void OnFrameworkUpdate(IFramework framework) => stepRunner.Update();

    public void StopStepRunner() => stepRunner.Clear();

    private void DrawStepRunnerBar()
    {
        if (!stepRunner.IsRunning)
        {
            return;
        }

        ImGui.TextColored(HeaderColor, Loc.Format(RelicsStrings.RunnerWorking, stepRunner.CurrentLabel ?? string.Empty));
        ImGui.SameLine();
        if (ImGui.SmallButton(RelicsStrings.RunnerStop + "##runner_stop"))
        {
            stepRunner.Stop();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(RelicsStrings.RunnerStopTooltip);
        }

        ImGui.Separator();
    }

    private void DrawStepRunner(RelicLine line, string stepName, int slot)
    {
        var ownership = GetOwnership();
        if (!LucisToolShortcut.Applies(line)
            || stepName == line.StepName(0)
            || LucisToolShortcut.IsUnlocked(line, ownership, slot)
            || LucisToolShortcut.SkippedSlots(line, ownership, config.LucisFirstJob).Contains(slot))
        {
            return;
        }

        var key = $"{line.CollectType}|{stepName}|{slot}";
        using (ImRaii.Disabled(stepRunner.IsRunning))
        {
            if (ImGui.Button(RelicsStrings.DoThisStep + "##runner_start"))
            {
                var (actions, manual) = PlanLucisStep(line, stepName, slot);
                stepRunner.Start(key, actions, manual);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(stepRunner.IsRunning ? RelicsStrings.RunnerAnotherStepIsRunning : RelicsStrings.DoThisStepTooltip);
        }

        if (stepRunner.Key == key && !stepRunner.IsRunning)
        {
            DrawStepRunnerResult();
        }

        ImGui.Spacing();
    }

    private void DrawStepRunnerResult()
    {
        ImGui.PushTextWrapPos(0f);
        if (stepRunner.FailedAction is { } failed)
        {
            ImGui.TextColored(BadColor, stepRunner.Error is { } error
                ? Loc.Format(RelicsStrings.RunnerStoppedAtBecause, failed, error)
                : Loc.Format(RelicsStrings.RunnerStoppedAt, failed));
        }
        else if (stepRunner.Finished)
        {
            ImGui.TextColored(GoodColor, RelicsStrings.RunnerDone);
        }

        if (stepRunner.Manual.Count > 0)
        {
            ImGui.TextColored(HeaderColor, RelicsStrings.RunnerStillYours);
            foreach (var line in stepRunner.Manual)
            {
                ImGui.BulletText(line);
            }
        }

        ImGui.PopTextWrapPos();
    }

    private (List<StepAction> Actions, List<string> Manual) PlanLucisStep(RelicLine line, string stepName, int slot)
    {
        List<StepAction> buys = [];
        List<StepAction> gathers = [];
        List<StepAction> fish = [];
        List<StepAction> crafts = [];
        List<string> manual = [];
        Dictionary<KnightshopperCurrency, List<StepItem>> purchases = [];
        StepItem? product = null;

        foreach (var item in GetStepItems(line, stepName, slot))
        {
            var remaining = item.Need > item.Owned ? item.Need - item.Owned : 0;
            if (remaining == 0 || item.IsPrecraft)
            {
                continue;
            }

            var what = $"{remaining:N0} × {item.Name}";
            var itemId = item.ItemId;
            switch (item.Obtain)
            {
                case "craft" when item.Depth == 0:
                    product = item;
                    break;
                case "gather" when item.Resolved && GatherChillIpc.IsReady && GatherChillIpc.CanGather(itemId):
                    gathers.Add(new(
                        Loc.Format(RelicsStrings.RunnerGather, what),
                        () => GatherChillIpc.TryStartJob(itemId, remaining, out var error) ? null : error,
                        GatherChillIpc.IsOwnJobActive,
                        () => StepItemRemaining(line, stepName, slot, itemId) == 0,
                        () => GatherChillIpc.TryCancelJob(out _)));
                    break;
                case "fish" when item.Resolved && WahToolsIpc.IsReady:
                    fish.Add(new(
                        Loc.Format(RelicsStrings.RunnerFish, what),
                        () => WahToolsIpc.TryCatch(itemId, remaining, out var error) ? null : error,
                        WahToolsIpc.IsBusy,
                        () => StepItemRemaining(line, stepName, slot, itemId) == 0,
                        WahToolsIpc.StopOurs,
                        WahToolsIpc.ReleaseIfOurs));
                    break;
                case "buy" when item.Resolved && KnightshopperIpc.IsReady && KnightshopperIpc.TryParseCurrency(item.ObtainVia, out var currency):
                    if (!purchases.TryGetValue(currency, out var list))
                    {
                        purchases[currency] = list = [];
                    }

                    list.Add(item);
                    break;
                default:
                    var plugin = item.Obtain switch
                    {
                        "gather" when !GatherChillIpc.IsReady => "Gather & Chill",
                        "fish" when !WahToolsIpc.IsReady => "WahTools",
                        "buy" when !KnightshopperIpc.IsReady && KnightshopperIpc.TryParseCurrency(item.ObtainVia, out _) => "Knightshopper",
                        _ => null,
                    };
                    var task = item.Obtain == "buy" && !string.IsNullOrEmpty(item.ObtainVia)
                        ? Loc.Format(RelicsStrings.RunnerManualBuy, what, GameText.Name(item.ObtainVia))
                        : Loc.Format(RelicsStrings.RunnerManualGet, what);
                    manual.Add(plugin is null ? task : Loc.Format(RelicsStrings.RunnerNeedsPlugin, task, plugin));
                    break;
            }
        }

        foreach (var (currency, items) in purchases)
        {
            // Knightshopper takes the bag total to reach, not the amount to buy.
            (uint ItemId, uint Quantity)[] targets = [.. items.Select(item => (item.ItemId, GetOnCharacterItemCount(item.ItemId) + item.Need - item.Owned))];
            uint[] ids = [.. items.Select(item => item.ItemId)];
            buys.Add(new(
                Loc.Format(RelicsStrings.RunnerBuy, string.Join(", ", items.Select(item => item.Name)), KnightshopperIpc.CurrencyLabel(currency)),
                () => KnightshopperIpc.TryStartItems(currency, targets, out var message) ? null : message,
                () => KnightshopperIpc.IsBusy() || KnightshopperIpc.GetActiveStatus() is { IsFinished: false },
                () => ids.All(id => StepItemRemaining(line, stepName, slot, id) == 0),
                () => KnightshopperIpc.CancelActive()));
        }

        if (product is { } craft)
        {
            var artisanStep = ArtisanIpc.ArtisanStepFor(stepName, slot, GetOnCharacterItemCount);
            var productId = craft.ItemId;
            if (slot <= 7 && ArtisanIpc.TryGetRelicToolListId(artisanStep, slot, out _))
            {
                crafts.Add(new(
                    Loc.Format(RelicsStrings.RunnerCraft, craft.Name),
                    () => ArtisanIpc.TryStartRelicToolList(artisanStep, slot, out var error) ? null : error,
                    ArtisanIpc.IsBusy,
                    () => StepItemRemaining(line, stepName, slot, productId) == 0,
                    () => { }));
            }
            else
            {
                var task = Loc.Format(RelicsStrings.RunnerManualGet, $"{craft.Need - craft.Owned:N0} × {craft.Name}");
                manual.Add(slot <= 7 && !ArtisanIpc.SupportsRelicToolLists ? Loc.Format(RelicsStrings.RunnerNeedsPlugin, task, "Artisan") : task);
            }
        }

        manual.Add(RelicsStrings.RunnerTradeAtTalan);
        return ([.. buys, .. gathers, .. fish, .. crafts], manual);
    }

    private uint StepItemRemaining(RelicLine line, string stepName, int slot, uint itemId)
    {
        InvalidateOwnedCountCache();
        foreach (var item in GetStepItems(line, stepName, slot))
        {
            if (item.ItemId == itemId)
            {
                return item.Need > item.Owned ? item.Need - item.Owned : 0;
            }
        }

        return 0;
    }
}
