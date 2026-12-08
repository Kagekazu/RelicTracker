using Dalamud.Plugin.Services;
using ECommons;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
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
        var lucis = LucisToolShortcut.Applies(line);
        if (lucis
                ? stepName == line.StepName(0)
                  || LucisToolShortcut.IsUnlocked(line, ownership, slot)
                  || LucisToolShortcut.SkippedSlots(line, ownership, config.LucisFirstJob).Contains(slot)
                : catalog.QuestsFor(line.CollectType, stepName) is null)
        {
            return;
        }

        if (CurrentStepTier(line, slot, ownership) != line.Steps.IndexOf(stepName))
        {
            return;
        }

        // Upgrade quests work on the job the player is on.
        var job = slot < line.JobList.Count ? line.JobList[slot] : null;
        var wrongJob = !lucis && !string.Equals(EnglishJobs.Current, job, StringComparison.OrdinalIgnoreCase);
        var gearset = wrongJob ? GearsetFor(job) : -1;
        var key = $"{line.CollectType}|{stepName}|{slot}";
        using (ImRaii.Disabled(stepRunner.IsRunning || (wrongJob && gearset < 0)))
        {
            if (ImGui.Button(RelicsStrings.DoThisStep + "##runner_start"))
            {
                var (actions, manual) = PlanStep(line, stepName, slot);
                if (wrongJob)
                {
                    actions.Insert(0, SwitchJobAction(job!, gearset));
                }

                stepRunner.Start(key, actions, manual);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(stepRunner.IsRunning ? RelicsStrings.RunnerAnotherStepIsRunning
                : wrongJob && gearset < 0 ? Loc.Format(RelicsStrings.RunnerNoGearsetFor, GameText.Job(job))
                : lucis ? RelicsStrings.DoThisStepTooltip
                : RelicsStrings.DoThisStepQuestTooltip);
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

    private (List<StepAction> Actions, List<string> Manual) PlanStep(RelicLine line, string stepName, int slot)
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

        List<StepAction> unlock = [];
        List<StepAction> turnIn = [];
        if (LucisToolShortcut.Applies(line))
        {
            manual.Add(RelicsStrings.RunnerTradeAtTalan);
        }
        else if (catalog.QuestsFor(line.CollectType, stepName) is { } quests)
        {
            PlanUpgradeQuests(line, stepName, slot, quests, unlock, turnIn, manual);
        }

        return ([.. unlock, .. buys, .. gathers, .. fish, .. crafts, .. turnIn], manual);
    }

    // Earlier quests come first; the one-time quest makes the first weapon of a step, later jobs use the repeatable one.
    private void PlanUpgradeQuests(
        RelicLine line, string stepName, int slot, StepQuests quests, List<StepAction> unlock, List<StepAction> turnIn, List<string> manual)
    {
        var upgrade = quests.OneTime.FirstOrDefault(id => !IsQuestDone(id + 65536u));
        if (upgrade == 0)
        {
            upgrade = quests.Repeatable.FirstOrDefault();
        }

        if (upgrade == 0)
        {
            return;
        }

        if (!QuestionableIpc.IsReady)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, Loc.Format(RelicsStrings.RunnerDoQuest, QuestName(upgrade)), "Questionable"));
            return;
        }

        if (quests.MainScenario.FirstOrDefault(id => !IsQuestDone(id + 65536u)) is var gate and not 0)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerFinishMainScenario, QuestName(gate)));
            return;
        }

        foreach (var questId in quests.Prerequisites.Where(id => id != upgrade && !IsQuestDone(id + 65536u)))
        {
            if (!QuestionableIpc.HasPath(questId))
            {
                manual.Add(Loc.Format(RelicsStrings.RunnerQuestHasNoPath, QuestName(questId)));
                return;
            }

            unlock.Add(QuestAction(questId, RelicsStrings.RunnerDoQuest, () => IsQuestDone(questId + 65536u)));
        }

        if (!QuestionableIpc.HasPath(upgrade))
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerQuestHasNoPath, QuestName(upgrade)));
            return;
        }

        var tier = line.Steps.IndexOf(stepName);
        turnIn.Add(QuestAction(upgrade, RelicsStrings.RunnerTurnInQuest, () =>
        {
            InvalidateOwnershipCache();
            return GetOwnership().IsStepDoneOrManual(line, slot, tier);
        }));
    }

    // Whether a quest can be accepted is checked when it starts: the quests before it unlock it.
    private static StepAction QuestAction(uint questId, string label, Func<bool> isDone)
    {
        var name = QuestName(questId);
        return new(
            Loc.Format(label, name),
            () => !QuestionableIpc.CanStart(questId) ? Loc.Format(RelicsStrings.RunnerQuestNotUnlocked, name)
                : QuestionableIpc.TryStart(questId, out var error) ? null
                : error,
            QuestionableIpc.IsRunning,
            isDone,
            QuestionableIpc.StopOurs,
            QuestionableIpc.Finished,
            QuestionableIpc.StopReason);
    }

    private static unsafe int GearsetFor(string? job)
    {
        uint classJob = 0;
        foreach (var row in GameSheets.English<ClassJob>())
        {
            if (string.Equals(row.Abbreviation.ToString(), job, StringComparison.OrdinalIgnoreCase))
            {
                classJob = row.RowId;
                break;
            }
        }

        var module = RaptureGearsetModule.Instance();
        if (classJob == 0 || module == null)
        {
            return -1;
        }

        foreach (ref var entry in module->Entries)
        {
            if (module->IsValidGearset(entry.Id) && entry.ClassJob == classJob)
            {
                return entry.Id;
            }
        }

        return -1;
    }

    private static StepAction SwitchJobAction(string job, int gearset) => new(
        Loc.Format(RelicsStrings.RunnerSwitchJob, GameText.Job(job)),
        () => EquipGearset(gearset),
        ConfirmMissingMainHand,
        () => string.Equals(EnglishJobs.Current, job, StringComparison.OrdinalIgnoreCase),
        () => { });

    private static unsafe string? EquipGearset(int gearset)
    {
        var module = RaptureGearsetModule.Instance();
        return module != null && module->EquipGearset(gearset) >= 0 ? null : RelicsStrings.RunnerCouldntSwitchJob;
    }

    // A gearset whose weapon was upgraded away asks "equip anyway?"; only answered while switching jobs.
    private static bool ConfirmMissingMainHand()
    {
        if (!GenericHelpers.TryGetAddonMaster<AddonMaster.SelectYesno>("SelectYesno", out var dialog) || !dialog.IsAddonReady)
        {
            return false;
        }

        dialog.Yes();
        return true;
    }

    private static string QuestName(uint questId)
    {
        var name = GameText.Sheet<Lumina.Excel.Sheets.Quest>().GetRowOrDefault(questId + 65536)?.Name.ToString() ?? string.Empty;
        name = new string([.. name.Where(ch => ch is < '\uE000' or > '\uF8FF')]).Trim();
        return name.Length > 0 ? name : questId.ToString();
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
