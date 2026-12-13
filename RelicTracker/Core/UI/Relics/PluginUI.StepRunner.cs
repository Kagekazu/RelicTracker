using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using ECommons;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Fates;
using RelicTracker.Runner.Occult;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private readonly StepRunner stepRunner = new(() => Environment.TickCount64);
    private string stepRunnerTitle = string.Empty;
    private RelicLine? chainLine;
    private int chainSlot;
    private int? chainLastTier;
    private bool chainPrepared;
    private readonly List<string> chainManual = [];
    private const long SaveIntervalMs = 60_000;
    private long lastSave;

    public void OnFrameworkUpdate(IFramework framework)
    {
        stepRunner.Update();
        TextAdvanceIpc.Update();
        leavingBell?.Update();
        if (chainLine is not null && !stepRunner.IsRunning)
        {
            ChainTick();
        }

        // A long run can end in a crash, so progress isn't only saved when the window closes.
        if (Environment.TickCount64 - lastSave >= SaveIntervalMs)
        {
            lastSave = Environment.TickCount64;
            config.PersistIfDirty();
        }
    }

    public void StopStepRunner()
    {
        chainLine = null;
        stepRunner.Clear();
    }

    // Runs after each stage run ends: the next stage, the preparation of later stages, or the end.
    private void ChainTick()
    {
        if (chainLine is not { } line)
        {
            return;
        }

        var slot = chainSlot;
        var job = slot < line.JobList.Count ? line.JobList[slot] : null;
        if (chainLastTier is not null)
        {
            chainManual.AddRange(stepRunner.Manual.Where(entry => !chainManual.Contains(entry)));
        }

        InvalidateOwnershipCache();
        var tiers = VisibleTierCount(line);
        var next = CurrentStepTier(line, slot, GetOwnership());
        var move = RelicChain.Next(next, tiers, chainLastTier, chainLastTier is not null && stepRunner.FailedAction is not null, chainPrepared);
        var title = $"{GameText.Name(line.CollectType)} ({GameText.Job(job)})";
        switch (move)
        {
            case ChainMove.Stage:
                chainLastTier = next;
                chainPrepared = false;
                StartStage(line, line.StepName(next), slot, withTurnIn: true,
                    Loc.Format(RelicsStrings.ChainStage, title, next + 1, tiers, GameText.Name(line.StepName(next))));
                break;
            case ChainMove.Prepare:
                chainPrepared = true;
                List<StepAction> actions = [];
                List<string> manual = [.. chainManual];
                for (var tier = next + 1; tier < tiers; tier++)
                {
                    var (stageActions, stageManual) = TryPlanStep(line, line.StepName(tier), slot, withTurnIn: false);
                    actions.AddRange(stageActions);
                    manual.AddRange(stageManual.Where(entry => !manual.Contains(entry)));
                }

                stepRunnerTitle = Loc.Format(RelicsStrings.ChainPreparing, title);
                StartRun($"{line.CollectType}|prepare|{slot}", actions, manual);
                break;
            default:
                chainLine = null;
                if (move != ChainMove.Failed)
                {
                    stepRunnerTitle = move == ChainMove.Finished ? Loc.Format(RelicsStrings.ChainFinished, title) : Loc.Format(RelicsStrings.ChainBlocked, title);
                    StartRun($"{line.CollectType}|chain|{slot}", [], [.. chainManual]);
                }

                break;
        }
    }

    private void StartRun(string key, IEnumerable<StepAction> actions, IReadOnlyList<string> manual)
    {
        stepRunner.Start(key, actions, manual);
        RunnerWindow.IsOpen = true;
    }

    public void DrawRunnerWindow()
    {
        if (stepRunner.Key is null)
        {
            ImGui.TextColored(MutedColor, RelicsStrings.RunnerIdle);
            return;
        }

        ImGui.TextColored(HeaderColor, stepRunnerTitle);
        DrawRunnerActions();
        if (stepRunner.IsRunning)
        {
            if (ImGui.Button(RelicsStrings.RunnerStop + "##runner_stop"))
            {
                chainLine = null;
                stepRunner.Stop();
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(RelicsStrings.RunnerStopTooltip);
            }

            ImGui.SameLine();
            DrawRunnerOpenRelic();
            return;
        }

        DrawStepRunnerResult();
        ImGui.Spacing();
        DrawRunnerOpenRelic();
        if (ImGui.Button(RelicsStrings.RunnerDismiss + "##runner_dismiss"))
        {
            StopStepRunner();
            RunnerWindow.IsOpen = false;
        }
    }

    // Closing the window while a run is going only hides it; the tab bar's marker brings it back.
    public void OnRunnerWindowClosed()
    {
        if (!stepRunner.IsRunning && chainLine is null)
        {
            StopStepRunner();
        }
    }

    private void DrawStepRunner(RelicLine line, string stepName, int slot, string? hint = null)
    {
        if (!StageRunnable(line, stepName, slot) || CurrentStepTier(line, slot, GetOwnership()) != line.Steps.IndexOf(stepName))
        {
            return;
        }

        var job = slot < line.JobList.Count ? line.JobList[slot] : null;
        var (wrongJob, gearset) = JobFor(line, stepName, job);
        using (ImRaii.Disabled(stepRunner.IsRunning || (wrongJob && gearset < 0)))
        {
            if (ImGui.Button(RelicsStrings.DoThisStep + "##runner_start"))
            {
                chainLine = null;
                StartStage(line, stepName, slot, withTurnIn: true, $"{GameText.Name(stepName)} ({GameText.Job(job)})");
            }
        }

        if (hint is not null && !stepRunner.IsRunning && !(wrongJob && gearset < 0))
        {
            ImGui.SameLine();
            DrawWrapped(MutedColor, hint);
        }

        if (stepRunner.IsRunning)
        {
            var thisStage = stepRunner.Key == $"{line.CollectType}|{stepName}|{slot}" || (chainLine == line && chainSlot == slot);
            DrawWrapped(MutedColor, thisStage ? RelicsStrings.RunnerRunningThisStage : RelicsStrings.RunnerAnotherStepIsRunning);
        }
        else if (wrongJob && gearset < 0)
        {
            DrawWrapped(WarningColor, Loc.Format(RelicsStrings.RunnerNoGearsetFor, GameText.Job(job)));
        }
    }

    // Upgrade quests and job-bound trades work on the job the player is on.
    private (bool WrongJob, int Gearset) JobFor(RelicLine line, string stepName, string? job)
    {
        var wrongJob = IsJobBound(line, stepName, line.JobList.IndexOf(job ?? string.Empty)) && !string.Equals(EnglishJobs.Current, job, StringComparison.OrdinalIgnoreCase);
        return (wrongJob, wrongJob ? GearsetFor(job) : -1);
    }

    private bool IsJobBound(RelicLine line, string stepName, int slot) =>
        !BuysLucisTool(line, stepName, slot)
        && (catalog.QuestsFor(line.CollectType, stepName) is not null || catalog.TradeFor(line.CollectType, stepName)?.JobBound == true);

    private void StartStage(RelicLine line, string stepName, int slot, bool withTurnIn, string title)
    {
        var job = slot < line.JobList.Count ? line.JobList[slot] : null;
        var (actions, manual) = TryPlanStep(line, stepName, slot, withTurnIn);
        var (wrongJob, gearset) = JobFor(line, stepName, job);
        if (wrongJob && gearset >= 0)
        {
            actions.Insert(0, SwitchJobAction(job!, gearset));
        }

        stepRunnerTitle = title;
        StartRun($"{line.CollectType}|{stepName}|{slot}", actions, manual);
    }

    private void DrawStepRunnerResult()
    {
        ImGui.PushTextWrapPos(0f);
        if (stepRunner.FailedAction is { } failed)
        {
            ImGui.TextColored(BadColor, stepRunner.Error is { } error
                ? Loc.Format(RelicsStrings.RunnerStoppedAtBecause, failed, error)
                : Loc.Format(RelicsStrings.RunnerStoppedAt, failed));
            if (stepRunner.Key?.StartsWith("materials|", StringComparison.Ordinal) != true)
            {
                ImGui.TextColored(MutedColor, RelicsStrings.RunnerFixThenRetry);
            }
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

    private (List<StepAction> Actions, List<string> Manual) TryPlanStep(RelicLine line, string stepName, int slot, bool withTurnIn = true)
    {
        try
        {
            return PlanStep(line, stepName, slot, withTurnIn);
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Planning {Line} / {Step} failed", line.CollectType, stepName);
            return ([], [RelicsStrings.RunnerPlanFailed]);
        }
    }

    private (List<StepAction> Actions, List<string> Manual) PlanStep(RelicLine line, string stepName, int slot, bool withTurnIn = true)
    {
        if (line.CollectType == CosmicLine)
        {
            return withTurnIn ? PlanCosmic(line, stepName, slot) : ([], []);
        }

        if (line.CollectType == ResplendentLine)
        {
            return withTurnIn && ResplendentFor(line, slot) is { } resplendent ? PlanResplendent(line, stepName, slot, resplendent) : ([], []);
        }

        if (BuysLucisTool(line, stepName, slot))
        {
            List<StepAction> purchase = [];
            List<string> left = [];
            if (withTurnIn)
            {
                PlanBuyTool(line, slot, line.TierCount - 1, "Gil", purchase, left);
            }

            return (purchase, left);
        }

        List<StepAction> buys = [];
        List<StepAction> gathers = [];
        List<StepAction> fish = [];
        List<StepAction> farms = [];
        Dictionary<(uint Horn, uint Quest), List<(uint Id, string Name)>> occultDrops = [];
        HashSet<uint> materialQuests = [];
        var quests = catalog.QuestsFor(line.CollectType, stepName)?.ForSlot(slot);
        // Farming that needs this stage's starting weapon equipped can't run ahead of the stage.
        var farmStep = catalog.FarmFor(line.CollectType, stepName) is { } farm && (withTurnIn || !farm.EquipPrevious) ? farm : null;
        List<StepAction> crafts = [];
        List<string> manual = [];
        Dictionary<KnightshopperCurrency, List<StepItem>> purchases = [];
        List<StepItem> products = [];

        foreach (var item in GetStepItems(line, stepName, slot))
        {
            var remaining = item.Need > item.Owned ? item.Need - item.Owned : 0;
            if (remaining == 0 || item.IsPrecraft)
            {
                continue;
            }

            if (item.UnlockQuest > 65536u)
            {
                materialQuests.Add(item.UnlockQuest - 65536u);
            }

            var what = $"{remaining:N0} × {item.Name}";
            var itemId = item.ItemId;
            switch (item.Obtain)
            {
                case "craft" when item.Depth == 0:
                    products.Add(item);
                    break;
                case "gather" when item.Resolved && GatherChillIpc.IsReady && GatherChillIpc.CanGather(itemId):
                    gathers.Add(new(
                        Loc.Format(RelicsStrings.RunnerGather, what),
                        () => GatherChillIpc.TryStartJob(itemId, remaining, out var error) ? null : error,
                        GatherChillIpc.IsOwnJobActive,
                        () => StepItemRemaining(line, stepName, slot, itemId) == 0,
                        GatherChillIpc.CancelOwnJob,
                        null,
                        GatherChillIpc.JobFailure));
                    break;
                case "fish" when ExchangeSourceFor(line, stepName, slot, [itemId]) is not null:
                    manual.Add(Loc.Format(RelicsStrings.RunnerCatchCollectable, what));
                    break;
                case "fish" when item.Resolved && WahToolsIpc.IsReady:
                    fish.Add(new(
                        Loc.Format(RelicsStrings.RunnerFish, what),
                        () => WahToolsIpc.TryCatch(itemId, remaining, out var error) ? null : error,
                        WahToolsIpc.IsCatching,
                        () => StepItemRemaining(line, stepName, slot, itemId) == 0,
                        WahToolsIpc.StopOurs,
                        WahToolsIpc.ReleaseIfOurs));
                    break;
                case "content" when itemId == Alexandrite && slot < line.JobList.Count:
                    PlanAlexandrite(item, line.JobList[slot], () => StepItemRemaining(line, stepName, slot, itemId) == 0, farms, manual);
                    break;
                case "content" when catalog.Farming!.Occult.TryGetValue(itemId, out var occult) && OccultPluginMissing(occult) is null
                                   && OccultQuestReachable(occult.Quest, withTurnIn ? quests : null):
                    if (!occultDrops.TryGetValue((occult.Territory, occult.Quest), out var drops))
                    {
                        occultDrops[(occult.Territory, occult.Quest)] = drops = [];
                    }

                    drops.Add((itemId, item.Name));
                    break;
                case "content" when farmStep is not null && catalog.Farming!.Items.TryGetValue(itemId, out var farmItem)
                                   && BossModIpc.IsReady && MappingTheRealmIpc.IsReady:
                    farms.Add(FarmAction(itemId, item.Name, farmItem, () => StepItemRemaining(line, stepName, slot, itemId) == 0));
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
                        "content" when catalog.Farming!.Occult.TryGetValue(itemId, out var occult) => OccultPluginMissing(occult)
                            ?? Loc.Format(RelicsStrings.RunnerQuestNotUnlocked, QuestName(occult.Quest - 65536u)),
                        "content" when farmStep is not null && catalog.Farming!.Items.ContainsKey(itemId) => !BossModIpc.IsReady ? "Boss Mod" : "MappingTheRealm",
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

        foreach (var ((horn, quest), drops) in occultDrops)
        {
            uint[] ids = [.. drops.Select(drop => drop.Id)];
            farms.Add(OccultAction(horn, quest, ids, string.Join(", ", drops.Select(drop => drop.Name)),
                () => ids.All(id => StepItemRemaining(line, stepName, slot, id) == 0)));
        }

        foreach (var (currency, items) in purchases)
        {
            if (currency == KnightshopperCurrency.Tomestone)
            {
                PlanTomestonePurchase(items, id => StepItemRemaining(line, stepName, slot, id), buys, manual);
                continue;
            }

            // Knightshopper takes the bag total to reach, not the amount to buy.
            (uint ItemId, uint Quantity)[] targets = [.. items.Select(item => (item.ItemId, GetOnCharacterItemCount(item.ItemId) + item.Need - item.Owned))];
            uint[] ids = [.. items.Select(item => item.ItemId)];
            buys.Add(KnightshopperAction(
                Loc.Format(RelicsStrings.RunnerBuy, string.Join(", ", items.Select(item => item.Name)), KnightshopperIpc.CurrencyLabel(currency)),
                currency,
                () => targets,
                () => ids.All(id => StepItemRemaining(line, stepName, slot, id) == 0)));
        }

        if (products.Count > 0)
        {
            var isTools = ExpansionNames.IsTools(line.Expansion);
            var artisanStep = isTools ? ArtisanIpc.ArtisanStepFor(stepName, slot, GetOnCharacterItemCount) : stepName;
            var craftSlot = isTools || ArtisanIpc.IsPerJobStep(stepName) ? slot : ArtisanIpc.AllClassesSlot;
            uint[] productIds = [.. products.Select(item => item.ItemId)];
            if ((!isTools || slot <= 7) && ArtisanIpc.TryGetRelicToolListId(artisanStep, craftSlot, out _))
            {
                // What the stage lists itself has its own action or manual entry; this is only what the recipes need on top.
                Dictionary<uint, int> listed = [];
                foreach (var item in GetStepItems(line, stepName, slot).Where(item => item.ItemId != 0 && item.Depth > 0))
                {
                    var bags = GetOnCharacterItemCount(item.ItemId);
                    listed[item.ItemId] = (int)(Math.Max(item.IsPrecraft ? Math.Min(item.Need, item.Owned) : item.Need, bags) - bags);
                }

                var job = CraftJob(line, slot);
                manual.AddRange(MissingForCraft(CraftMaterials(CraftTargets(line, stepName, slot), job, itemId => listed.GetValueOrDefault(itemId)))
                    .Select(what => Loc.Format(RelicsStrings.RunnerManualGet, what)));
                crafts.Add(WithCraftPrep(new(
                    Loc.Format(RelicsStrings.RunnerCraft, string.Join(", ", products.Select(item => item.Name))),
                    () => ArtisanIpc.TryStartRelicToolList(artisanStep, craftSlot, out var error) ? null : error,
                    ArtisanIpc.IsCrafting,
                    () => productIds.All(id => StepItemRemaining(line, stepName, slot, id) == 0),
                    () => { },
                    null,
                    () => ArtisanIpc.IsListHalted() ? Resources.Integrations.IntegrationsStrings.ArtisanPausedTheList
                        : products.Any(item => item.Hq && GetOnCharacterItemCount(item.ItemId) > GetOnCharacterHqCount(item.ItemId)) ? RelicsStrings.CraftNeedsHighQuality : null), () => CraftTargets(line, stepName, slot), job));
            }
            else
            {
                foreach (var craft in products)
                {
                    var task = Loc.Format(RelicsStrings.RunnerManualGet, $"{craft.Need - craft.Owned:N0} × {craft.Name}");
                    manual.Add((!isTools || slot <= 7) && !ArtisanIpc.SupportsRelicToolLists ? Loc.Format(RelicsStrings.RunnerNeedsPlugin, task, "Artisan") : task);
                }
            }
        }

        List<StepAction> restock = [];
        var stored = PlanRestock(line, stepName, slot);
        if (stored.Requests.Count > 0 && MappingTheRealmIpc.IsReady)
        {
            restock.Add(RestockAction(stored.Names, () => PlanRestock(line, stepName, slot).Requests));
        }
        else if (stored.Requests.Count > 0)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, Loc.Format(RelicsStrings.RunnerTakeFromRetainers, string.Join(", ", stored.Names)), "MappingTheRealm"));
        }

        if (stored.Elsewhere.Count > 0)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerTakeFromStorage, string.Join(", ", stored.Elsewhere)));
        }

        if (ZodiacMelding(line, stepName, slot) is { } melding)
        {
            manual.Add(melding);
        }

        // Materials no plugin can get (Bozja drops) would make the turn-in stop halfway.
        var materialsMissing = manual.Count > 0;
        TurnInPlan ending = new();
        var (unlock, handIns, turnIn) = (ending.Unlock, ending.HandIns, ending.TurnIn);
        var trade = catalog.TradeFor(line.CollectType, stepName);
        // Phantom: a stage's one-time quest gives its first weapon; later jobs trade at the NPC.
        if (quests is not null && (trade is null || quests.OneTime.Any(id => !IsQuestDone(id + 65536u))))
        {
            PlanUpgradeQuests(line, stepName, slot, quests, materialQuests, unlock, handIns, turnIn, manual);
            materialsMissing |= PlanExchange(line, stepName, slot, gathers, turnIn, manual);
        }
        else if (trade is not null && slot < trade.Slots.Count && (quests is null || PlanPrerequisites(quests, [], materialQuests, unlock, handIns, manual)))
        {
            PlanTrade(line, stepName, slot, trade, turnIn, manual);
        }

        if (ending.Hold(withTurnIn, materialsMissing))
        {
            manual.Add(RelicsStrings.RunnerTurnInAfterMaterials);
        }

        if (farms.Count > 0 && farmStep?.EquipPrevious == true && line.Steps.IndexOf(stepName) is var tier and > 0)
        {
            farms.Insert(0, EquipRelicAction(line.RelicId(slot, tier - 1)));
        }

        if (gathers.Count + fish.Count > 0 && slot < line.JobList.Count && line.JobList[slot] is "MIN" or "BTN" or "FSH"
            && ToolLines.TryGetValue(line.CollectType, out var toolLine) && toolLine.EquipToGatherFrom is { } from
            && line.Steps.IndexOf(stepName) is var toolTier and > 0 && toolTier >= line.Steps.IndexOf(from))
        {
            (gathers.Count > 0 ? gathers : fish).Insert(0, EquipRelicAction(line.RelicId(slot, toolTier - 1)));
        }

        // Gathering and crafting change the job the player started on.
        List<StepAction> jobBack = [];
        if (handIns.Count + turnIn.Count > 0 && gathers.Count + fish.Count + crafts.Count > 0 && slot < line.JobList.Count
            && IsJobBound(line, stepName, slot) && GearsetFor(line.JobList[slot]) is var set and >= 0)
        {
            jobBack.Add(SwitchJobAction(line.JobList[slot], set));
        }

        return ([.. unlock, .. buys, .. gathers, .. fish, .. farms, .. restock, .. crafts, .. jobBack, .. handIns, .. turnIn], manual);
    }

    // Earlier quests come first; the one-time quest makes the first weapon of a step, later jobs use the repeatable ones, in order.
    private void PlanUpgradeQuests(
        RelicLine line, string stepName, int slot, StepQuests quests, IReadOnlySet<uint> materialQuests,
        List<StepAction> unlock, List<StepAction> handIns, List<StepAction> turnIn, List<string> manual)
    {
        var upgrade = quests.OneTime.FirstOrDefault(id => !IsQuestDone(id + 65536u)) is var oneTime and not 0 ? oneTime : quests.Repeatable.FirstOrDefault();
        if (upgrade == 0)
        {
            ToolLines.TryGetValue(line.CollectType, out var toolLine);
            if (toolLine is not null && GetOnCharacterItemCount(toolLine.Coffer) > 0)
            {
                manual.Add(Loc.Format(RelicsStrings.OpenToolCoffer, ItemDisplayNames.Resolve(toolLine.Coffer, string.Empty)));
                return;
            }

            // After the first class's coffer, the other classes' base tools are bought.
            if (toolLine is not null && line.Steps.IndexOf(stepName) == 0)
            {
                PlanBuyTool(line, slot, 0, toolLine.BaseToolCurrency, turnIn, manual);
                return;
            }

            manual.Add(stepName == "Zodiac" ? RelicsStrings.ZodiacRecreationManual : RelicsStrings.RunnerTradeForWeapon);
            return;
        }

        if (LucisToolShortcut.Applies(line) && slot < line.JobList.Count && JobLevel(JobOf(line.JobList[slot])) < LucisToolShortcut.QuestLevel)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerLevelClass, GameText.Job(line.JobList[slot]), LucisToolShortcut.QuestLevel));
            return;
        }

        // The first quest of these tool lines gives a coffer, not the tool: it counts as done once completed.
        var coffer = line.Steps.IndexOf(stepName) == 0 && ToolLines.TryGetValue(line.CollectType, out var coffered) ? coffered.Coffer : 0u;
        var givesCoffer = coffer != 0;

        if (!QuestionableIpc.IsReady)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, Loc.Format(RelicsStrings.RunnerDoQuest, QuestName(upgrade)), "Questionable"));
            return;
        }

        if (!PlanPrerequisites(quests, [upgrade], materialQuests, unlock, handIns, manual))
        {
            return;
        }

        foreach (var itemQuest in quests.ItemQuests.Where(entry => GetOnCharacterItemCount(entry.Item) == 0))
        {
            if (!QuestionableIpc.HasPath(itemQuest.Quest))
            {
                manual.Add(Loc.Format(RelicsStrings.RunnerQuestHasNoPath, QuestName(itemQuest.Quest)));
                return;
            }

            bool held() => GetOnCharacterItemCount(itemQuest.Item) > 0;
            if (itemQuest.FromSequence > 0)
            {
                // Handed over already once the upgrade quest is past the step that takes it.
                if (QuestSequence(upgrade) > itemQuest.FromSequence)
                {
                    continue;
                }

                turnIn.Add(QuestAction(upgrade, RelicsStrings.RunnerDoQuest, () => held() || QuestSequence(upgrade) >= itemQuest.FromSequence));
            }

            turnIn.Add(QuestAction(itemQuest.Quest, RelicsStrings.RunnerDoQuest, held));
        }

        if (!QuestionableIpc.HasPath(upgrade))
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerQuestHasNoPath, QuestName(upgrade)));
            return;
        }

        var tier = line.Steps.IndexOf(stepName);
        if (tier > 0 && slot < line.JobList.Count)
        {
            AddSwapOut(line.RelicId(slot, tier - 1), line.JobList[slot], turnIn);
        }

        turnIn.Add(QuestAction(upgrade, RelicsStrings.RunnerTurnInQuest,
            () => StepDoneNow(line, slot, tier) || (givesCoffer && IsQuestDone(upgrade + 65536u))));
        if (givesCoffer)
        {
            manual.Add(Loc.Format(RelicsStrings.OpenToolCoffer, ItemDisplayNames.Resolve(coffer, string.Empty)));
        }
    }

    private bool BuysLucisTool(RelicLine line, string stepName, int slot) =>
        LucisToolShortcut.Applies(line) && slot >= 0 && LucisToolShortcut.IsUnlocked(line, GetOwnership(), slot)
        && (stepName != line.StepName(0)
            || catalog.QuestsFor(line.CollectType, stepName)?.ForSlot(slot)?.OneTime.All(id => IsQuestDone(id + 65536u)) == true);

    private void PlanBuyTool(RelicLine line, int slot, int tier, string currencyName, List<StepAction> actions, List<string> manual)
    {
        var tool = line.RelicId(slot, tier);
        var name = ItemDisplayNames.Resolve(tool, string.Empty);
        if (!KnightshopperIpc.IsReady || !KnightshopperIpc.TryParseCurrency(currencyName, out var currency))
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, Loc.Format(RelicsStrings.RunnerManualBuy, name, GameText.Name(currencyName)), "Knightshopper"));
            return;
        }

        actions.Add(KnightshopperAction(
            Loc.Format(RelicsStrings.RunnerBuy, name, KnightshopperIpc.CurrencyLabel(currency)),
            currency,
            () => [(tool, GetOnCharacterItemCount(tool) + 1)],
            () => StepDoneNow(line, slot, tier)));
    }

    private void PlanTrade(RelicLine line, string stepName, int slot, StepTrade trade, List<StepAction> turnIn, List<string> manual)
    {
        if (trade.Talks is { Count: > 0 } talks)
        {
            PlanTalk(line, stepName, slot, trade, talks, turnIn, manual);
            return;
        }

        var missing = !MappingTheRealmIpc.IsReady ? "MappingTheRealm" : !TextAdvanceIpc.IsEnabled ? "TextAdvance" : null;
        if (missing is not null)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, Loc.Format(RelicsStrings.RunnerTradeFor, ItemDisplayNames.Resolve(trade.Slots[slot].Item, string.Empty)), missing));
            return;
        }

        var tier = line.Steps.IndexOf(stepName);
        if (tier > 0 && slot < line.JobList.Count)
        {
            AddSwapOut(line.RelicId(slot, tier - 1), line.JobList[slot], turnIn);
        }

        var entry = trade.Slots[slot];
        foreach (var before in entry.Before.Where(before => before.Cost == 0 || GetOnCharacterItemCount(before.Cost) > 0))
        {
            var item = before.Item;
            turnIn.Add(TradeAction(trade, before, () => GetOnCharacterItemCount(item) > 0));
        }

        turnIn.Add(TradeAction(trade, new(entry.Shop, entry.Item), () => StepDoneNow(line, slot, tier)));
    }

    // Zodiac at Jalzahn: Nexus soulglazes the Novus first and needs full light; Zeta needs all twelve Mahatma.
    private void PlanTalk(RelicLine line, string stepName, int slot, StepTrade trade, List<StepTalk> talks, List<StepAction> turnIn, List<string> manual)
    {
        var tier = line.Steps.IndexOf(stepName);
        var from = line.RelicId(slot, tier - 1);
        var job = slot < line.JobList.Count ? line.JobList[slot] : string.Empty;
        var missing = !MappingTheRealmIpc.IsReady ? "MappingTheRealm" : !TextAdvanceIpc.IsEnabled ? "TextAdvance" : null;
        if (missing is not null)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, Loc.Format(RelicsStrings.RunnerTradeFor, ItemDisplayNames.Resolve(trade.Slots[slot].Item, string.Empty)), missing));
            return;
        }

        // The books run first, then the Jalzahn trade below; the runner stops before the trade if books are left.
        if (stepName == "Animus" && !ZodiacProgress.BooksComplete(from))
        {
            turnIn.Add(BooksAction(from, job));
        }

        if (stepName == "Animus" && from == CurtanaAtma && !ZodiacProgress.BooksComplete(HolyShieldAtma))
        {
            manual.Add(RelicsStrings.ZodiacShieldBooks);
            return;
        }

        if (stepName == "Novus" && ZodiacProgress.Scroll(NovusOf(line, slot)) is var scroll && scroll.Infused < scroll.Limit)
        {
            manual.Add(Loc.Format(RelicsStrings.ZodiacFillScroll, ItemDisplayNames.Resolve(scroll.Item, string.Empty), scroll.Infused, scroll.Limit));
            return;
        }

        var talk = talks[^1];
        // Nexus: soulglaze the Novus, then fill its light; the runner stops before the trade if light is short.
        // A Paladin's Holy Shield Novus carries its own light, so it is soulglazed and worn too.
        if (talks.Count > 1)
        {
            var shield = string.Equals(job, "PLD", StringComparison.OrdinalIgnoreCase) ? HolyShieldNovus : 0u;
            foreach (var novus in shield == 0 ? [from] : new[] { from, shield })
            {
                if (ZodiacProgress.Light(novus) is null)
                {
                    turnIn.Add(TalkAction(trade, talks[0], novus, () => ZodiacProgress.Light(novus) is not null));
                }
            }

            bool LightFull() => ZodiacProgress.Light(from) >= ZodiacProgress.FullLight
                                && (shield == 0 || ZodiacProgress.Light(shield) >= ZodiacProgress.FullLight);
            if (!LightFull())
            {
                turnIn.Add(GrindAction(RelicsStrings.RunnerGrindLight, from, job, () => LightProgress(from) + (shield == 0 ? 0 : LightProgress(shield)),
                    LightFull, (_, _) => true, shield));
            }
        }

        if (stepName == "Zeta" && ZodiacProgress.Mahatma(from) is not { Complete: true })
        {
            turnIn.Add(GrindAction(RelicsStrings.RunnerGrindMahatma, from, job, () => (MahatmaProgress(from) * 1_000) + (int)Math.Min(PoeticsHeld(), PoeticsPerMahatma),
                () => ZodiacProgress.Mahatma(from) is { Complete: true }, MahatmaReady(from, job)));
        }

        AddSwapOut(from, job, turnIn);
        turnIn.Add(TalkAction(trade, talk, from, () => StepDoneNow(line, slot, tier)));
    }

    private StepAction TalkAction(StepTrade trade, StepTalk talk, uint fromWeapon, Func<bool> isDone)
    {
        TalkTrade? run = null;
        var mainOption = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.CustomTalk>().GetRowOrDefault(talk.CustomTalk)?.MainOption.ExtractText() ?? string.Empty;
        var weaponName = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(fromWeapon)?.Name.ExtractText() ?? string.Empty;
        var expected = ScriptQuestion(talk.Script, talk.Question ?? "YESNO_MESSAGE", weaponName);
        var isMenuEntry = talk.Option is not null
            ? ScriptOption(new ScriptMenu(talk.Script, talk.Option, talk.NotOptions))
            : entry => string.Equals(entry, mainOption, StringComparison.OrdinalIgnoreCase);
        return new(
            Loc.Format(RelicsStrings.RunnerTalkTo, mainOption),
            () =>
            {
                run = new(new GameTradeWorld(trade.Npc, trade.Territory, skipTalk: true), () => Environment.TickCount64, isMenuEntry, weaponName, expected, isDone,
                    confirmUpgrade: true);
                run.Start();
                return null;
            },
            () =>
            {
                run?.Update();
                return run is { Finished: false };
            },
            isDone,
            () => run?.Abort(),
            null,
            () => run is { Failure: not TradeFailure.None } failed ? TalkFailureText(failed.Failure, failed.Detail, weaponName) : null,
            DrivesItself: true);
    }

    private static string TalkFailureText(TradeFailure failure, string? detail, string weaponName) => failure switch
    {
        TradeFailure.NoShopRow => Loc.Format(RelicsStrings.TalkRelicNotListed, weaponName),
        TradeFailure.HandInTimedOut => RelicsStrings.TalkDidntFinish,
        _ => TradeFailureText(failure, detail),
    };

    // The yes/no the script asks, in the client language; its item names are macros, so match the text around them.
    private static Func<string, bool>? ScriptQuestion(string script, string suffix, string weaponName)
    {
        if (ScriptLine(script, suffix) is not { } text || text.ExtractText().Contains('★'))
        {
            return null;
        }

        // Eureka's yes/no doesn't name the weapon; Jalzahn's does.
        var namesWeapon = text.Any(payload => payload.Type != Lumina.Text.ReadOnly.ReadOnlySePayloadType.Text);
        return question => (!namesWeapon || question.Contains(weaponName, StringComparison.OrdinalIgnoreCase)) && TextMatches(text, question);
    }

    // A script menu entry in the client language; NotOptions are plain lines that would also match (the DoW/DoM variants).
    private static Func<string, bool> ScriptOption(ScriptMenu menu)
    {
        var option = ScriptLine(menu.Script, menu.Option);
        var excluded = menu.NotOptions.Select(key => ScriptLine(menu.Script, key)?.ExtractText().Trim()).OfType<string>().ToList();
        return entry => option is { } text && !excluded.Contains(entry, StringComparer.Ordinal) && TextMatches(text, entry);
    }

    private static Lumina.Text.ReadOnly.ReadOnlySeString? ScriptLine(string script, string suffix)
    {
        var key = $"TEXT_{script[(script.LastIndexOf('/') + 1)..].ToUpperInvariant()}_{suffix}";
        try
        {
            foreach (var row in Svc.Data.GetExcelSheet<ScriptText>(name: script))
            {
                if (row.Key.ExtractText() == key)
                {
                    return row.Value;
                }
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Could not read {Script}.", script);
        }

        return null;
    }

    // The runner polls IsBusy every frame, so it also drives the trade.
    private StepAction TradeAction(StepTrade trade, ShopExchange exchange, Func<bool> isDone)
    {
        TradeExchange? run = null;
        var shopName = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.SpecialShop>().GetRowOrDefault(exchange.Shop)?.Name.ToString() ?? string.Empty;
        var isMenuEntry = trade.Menu is { } menu ? ScriptOption(menu) : entry => string.Equals(entry, shopName, StringComparison.OrdinalIgnoreCase);
        return new(
            Loc.Format(RelicsStrings.RunnerTradeFor, ItemDisplayNames.Resolve(exchange.Item, string.Empty)),
            () =>
            {
                run = new(new GameTradeWorld(trade.Npc, trade.Territory), () => Environment.TickCount64, isMenuEntry, exchange.Item, isDone, isHarmless: IsHarmlessTradeQuestion);
                run.Start();
                return null;
            },
            () =>
            {
                run?.Update();
                return run is { Finished: false };
            },
            isDone,
            () => run?.Abort(),
            null,
            () => run is { Failure: not TradeFailure.None } failed ? TradeFailureText(failed.Failure, failed.Detail) : null,
            DrivesItself: true);
    }

    // "You cannot currently equip this item" (another class is fine) and "trade a high-quality item". Melded materia is never given up.
    private static readonly uint[] HarmlessTradeQuestions = [2436, 102434];

    private static bool IsHarmlessTradeQuestion(string shown)
    {
        var sheet = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Addon>();
        return HarmlessTradeQuestions.Any(row => sheet.GetRowOrDefault(row)?.Text is { } question && TextMatches(question, shown));
    }

    private static string TradeFailureText(TradeFailure failure, string? detail) => failure switch
    {
        TradeFailure.Travel => detail ?? RelicsStrings.TradeCouldntReachNpc,
        TradeFailure.NoNpc => RelicsStrings.TradeNpcDidntAnswer,
        TradeFailure.NoMenuEntry => Loc.Format(RelicsStrings.TradeNoMenuEntry, detail ?? string.Empty),
        TradeFailure.NoShopRow => RelicsStrings.TradeItemNotInShop,
        TradeFailure.WrongItem => RelicsStrings.TradeWrongItemCancelled,
        TradeFailure.Question => Loc.Format(RelicsStrings.TradeGameAsked, detail ?? string.Empty),
        TradeFailure.NoHandIn or TradeFailure.HandInTimedOut when TextAdvanceIpc.IsPaused() => RelicsStrings.TradeTextAdvancePaused,
        TradeFailure.NoHandIn => RelicsStrings.TradeTextAdvanceBusy,
        TradeFailure.HandInTimedOut => RelicsStrings.TradeHandInDidntFinish,
        _ => string.Empty,
    };

    // From the first quest that takes this step's materials on, prerequisites wait until the materials are in.
    private bool PlanPrerequisites(
        StepQuests quests, IReadOnlyCollection<uint> skip, IReadOnlySet<uint> materialQuests, List<StepAction> unlock, List<StepAction> handIns, List<string> manual)
    {
        var target = unlock;
        if (quests.MainScenario.FirstOrDefault(id => !IsQuestDone(id + 65536u)) is var gate and not 0)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerFinishMainScenario, QuestName(gate)));
            return false;
        }

        foreach (var questId in quests.Prerequisites.Where(id => !skip.Contains(id) && !IsQuestDone(id + 65536u)))
        {
            if (!QuestionableIpc.IsReady)
            {
                manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, Loc.Format(RelicsStrings.RunnerDoQuest, QuestName(questId)), "Questionable"));
                return false;
            }

            if (!QuestionableIpc.HasPath(questId))
            {
                manual.Add(Loc.Format(RelicsStrings.RunnerQuestHasNoPath, QuestName(questId)));
                return false;
            }

            if (materialQuests.Contains(questId))
            {
                target = handIns;
            }

            target.Add(QuestAction(questId, RelicsStrings.RunnerDoQuest, () => IsQuestDone(questId + 65536u)));
        }

        return true;
    }

    // Whether a quest can be accepted is checked when it starts: the quests before it unlock it.
    // Taking TextAdvance's external control here would lock Questionable out of it and stall the quest.
    private static StepAction QuestAction(uint questId, string label, Func<bool> isDone)
    {
        var name = QuestName(questId);
        return new(
            Loc.Format(label, name),
            () =>
            {
                if (!QuestionableIpc.CanStart(questId))
                {
                    return QuestionableIpc.LockedReason(questId) is { } why
                        ? Loc.Format(RelicsStrings.RunnerQuestNotUnlockedBecause, name, why)
                        : Loc.Format(RelicsStrings.RunnerQuestNotUnlocked, name);
                }

                return QuestionableIpc.TryStart(questId, out var error) ? null : error;
            },
            QuestionableIpc.IsRunning,
            isDone,
            QuestionableIpc.StopOurs,
            QuestionableIpc.Finished,
            QuestionableIpc.StopReason);
    }

    private const long GearRetryMs = 10_000;
    private const long GearAttemptMs = 1_000;

    private static unsafe int GearsetFor(string? job)
    {
        var classJob = (uint)JobOf(job);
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

    private static StepAction SwitchJobAction(string job, int gearset)
    {
        var change = RetryAction(
            Loc.Format(RelicsStrings.RunnerSwitchJob, GameText.Job(job)),
            () => EquipGearset(gearset),
            () => string.Equals(EnglishJobs.Current, job, StringComparison.OrdinalIgnoreCase),
            RelicsStrings.RunnerCouldntSwitchJob);
        return change with { IsBusy = () => ConfirmMissingMainHand() || change.IsBusy() };
    }

    // The game refuses gear and job changes for a moment after crafting, a duty or a conversation.
    private static StepAction RetryAction(string label, Func<bool> attempt, Func<bool> done, string failure)
    {
        var started = 0L;
        var tried = 0L;
        return new(
            label,
            () =>
            {
                started = Environment.TickCount64;
                tried = 0;
                return null;
            },
            () =>
            {
                var now = Environment.TickCount64;
                if (done() || now - started > GearRetryMs)
                {
                    return false;
                }

                if (now - tried >= GearAttemptMs)
                {
                    tried = now;
                    attempt();
                }

                return true;
            },
            done,
            () => { },
            null,
            () => failure,
            DrivesItself: true);
    }

    private static unsafe bool EquipGearset(int gearset)
    {
        var module = RaptureGearsetModule.Instance();
        return module != null && module->EquipGearset(gearset) >= 0;
    }

    // A gearset whose weapon was upgraded away asks to equip a replacement (Addon 4384/4385/4388); only that prompt is answered.
    private static readonly uint[] MissingGearPrompts = [4384, 4385, 4388];

    private static bool ConfirmMissingMainHand()
    {
        if (!GenericHelpers.TryGetAddonMaster<AddonMaster.SelectYesno>("SelectYesno", out var dialog) || !dialog.IsAddonReady)
        {
            return false;
        }

        var text = dialog.Text;
        var sheet = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Addon>();
        if (MissingGearPrompts.Any(row => sheet.GetRowOrDefault(row)?.Text is { } prompt && TextMatches(prompt, text)))
        {
            dialog.Yes();
        }

        return true;
    }

    // Compares on-screen text with a sheet string whose macros (item names, numbers) are filled in by the game.
    private static bool TextMatches(Lumina.Text.ReadOnly.ReadOnlySeString template, string shown)
    {
        List<(string Text, bool IsText)> pieces = [];
        foreach (var payload in template)
        {
            var isText = payload.Type == Lumina.Text.ReadOnly.ReadOnlySePayloadType.Text;
            pieces.Add((isText ? System.Text.Encoding.UTF8.GetString(payload.Body.Span).Trim() : string.Empty, isText));
        }

        return pieces.Count > 0 && ScriptMatch.Matches(pieces, shown);
    }

    // Farms FATEs for one drop; the zone it finally drops in is remembered and tried first next time.
    private StepAction FarmAction(uint itemId, string itemName, FarmItem farmItem, Func<bool> isDone)
    {
        FateFarm? run = null;
        return new(
            Loc.Format(RelicsStrings.RunnerFarmFates, itemName),
            () =>
            {
                run = new(new GameFateWorld(catalog.Farming!.EscortRule), () => Environment.TickCount64, DropZones(), isDone);
                run.Start();
                return null;
            },
            () =>
            {
                run?.Update();
                return run is { Finished: false };
            },
            isDone,
            () => run?.Abort(),
            () =>
            {
                if (run is { Failure: FarmFailure.None } && isDone() && config.FateDropZones.GetValueOrDefault(itemId) != run.CurrentZone)
                {
                    config.FateDropZones[itemId] = run.CurrentZone;
                    config.OnSettingChanged();
                }
            },
            () => run is { Failure: not FarmFailure.None } failed ? FarmFailureText(failed) : null,
            DrivesItself: true);

        // Read when the farm starts: the farms before it in the same run may have found their zones.
        List<uint> DropZones()
        {
            List<uint> zones = [.. farmItem.Zones];
            if (config.FateDropZones.TryGetValue(itemId, out var learned) && zones.Remove(learned))
            {
                zones.Insert(0, learned);
                return zones;
            }

            // A zone known to drop a different item of the same kind can't be this one's.
            var taken = config.FateDropZones.Where(entry => entry.Key != itemId).Select(entry => entry.Value).ToHashSet();
            if (zones.Any(zone => !taken.Contains(zone)))
            {
                zones.RemoveAll(taken.Contains);
            }

            return zones;
        }
    }

    private const uint PhantomVillage = 1278;
    private const uint Jeffroy = 1053611;
    private const string JeffroyScript = "custom/009/CtsMkdEntrance_00929";

    // Questionable is only needed to accept the quest the drops depend on.
    private static string? OccultPluginMissing(OccultFarmItem occult) =>
        !BocchiIpc.IsReady ? "BOCCHI"
        : !MappingTheRealmIpc.IsReady ? "MappingTheRealm"
        : !TextAdvanceIpc.IsEnabled ? "TextAdvance"
        : !QuestionableIpc.IsReady && !QuestManager.IsQuestComplete(occult.Quest) && !IsQuestAccepted(occult.Quest) ? "Questionable"
        : null;

    // Earlier quests still to do are planned first and unlock it; otherwise it must be accepted or ready to accept.
    private bool OccultQuestReachable(uint quest, StepQuests? quests)
    {
        var questId = quest - 65536u;
        return IsQuestAccepted(quest) || QuestionableIpc.CanStart(questId)
               || quests?.Prerequisites.TakeWhile(id => id != questId).Any(id => !IsQuestDone(id + 65536u)) == true;
    }

    private static unsafe bool IsQuestAccepted(uint quest) =>
        QuestManager.Instance() is var manager && manager != null && manager->IsQuestAccepted(quest);

    // The Horns are queued for at Jeffroy in the Phantom Village: his menu names the content, then a Yes./No. menu confirms.
    private StepAction OccultAction(uint horn, uint quest, uint[] items, string itemNames, Func<bool> isDone)
    {
        OccultFarm? run = null;
        var occult = catalog.Farming!.Occult.Values.First(entry => entry.Territory == horn && entry.Quest == quest);
        uint[] fates = [.. catalog.Farming.Occult.Where(entry => items.Contains(entry.Key)).SelectMany(entry => entry.Value.Fates).Distinct()];
        uint[] encounters = [.. catalog.Farming.Occult.Where(entry => items.Contains(entry.Key)).SelectMany(entry => entry.Value.CriticalEncounters).Distinct()];
        var content = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.ContentFinderCondition>().GetRowOrDefault(occult.Content)?.Name.ExtractText() ?? string.Empty;
        var yes = ScriptLine(JeffroyScript, "A1_000_005")?.ExtractText().Trim() ?? string.Empty;
        return new(
            Loc.Format(RelicsStrings.RunnerFarmOccult, itemNames),
            () =>
            {
                if (content.Length == 0 || yes.Length == 0)
                {
                    return RelicsStrings.OccultCouldntQueue;
                }

                run = new(new GameOccultWorld(quest, content, fates, encounters), () => Environment.TickCount64, horn,
                    () => new TalkTrade(new GameTradeWorld(Jeffroy, PhantomVillage, skipTalk: true), () => Environment.TickCount64,
                        entry => entry.Contains(content, StringComparison.OrdinalIgnoreCase), yes, null,
                        () => Svc.Condition[ConditionFlag.InDutyQueue] || Svc.Condition[ConditionFlag.WaitingForDutyFinder] || Svc.ClientState.TerritoryType == horn),
                    isDone);
                run.Start();
                return null;
            },
            () =>
            {
                run?.Update();
                return run is { Finished: false };
            },
            isDone,
            () => run?.Abort(),
            null,
            () => run is { Failure: not OccultFailure.None } failed ? OccultFailureText(failed) : null,
            DrivesItself: true);
    }

    private static string OccultFailureText(OccultFarm farm) => farm.Failure switch
    {
        OccultFailure.Quest => farm.Detail ?? RelicsStrings.OccultQuestNotAccepted,
        OccultFailure.Entry => farm.Detail ?? RelicsStrings.OccultCouldntQueue,
        OccultFailure.Queue => RelicsStrings.OccultQueueDidntPop,
        OccultFailure.Farm => farm.Detail ?? RelicsStrings.OccultBocchiStopped,
        OccultFailure.OtherQueue => RelicsStrings.OccultAlreadyQueued,
        _ => string.Empty,
    };

    private static string FarmFailureText(FateFarm farm) => farm.Failure switch
    {
        FarmFailure.Died => RelicsStrings.FarmStoppedYouDied,
        FarmFailure.Duty => RelicsStrings.FarmStoppedForDuty,
        FarmFailure.Travel => farm.Detail ?? RelicsStrings.TradeCouldntReachNpc,
        FarmFailure.Fighting => farm.Detail ?? RelicsStrings.FarmBossModRefused,
        _ => string.Empty,
    };

    private const ushort MainHand = 0;
    private const ushort OffHand = 1;
    private static readonly InventoryType[] Bags = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];

    private static StepAction EquipRelicAction(uint weapon) => EquipAction(weapon, InventoryType.ArmoryMainHand, MainHand);

    private static StepAction EquipOffHandAction(uint shield) => EquipAction(shield, InventoryType.ArmoryOffHand, OffHand);

    private static StepAction EquipAction(uint item, InventoryType armoury, ushort slot) => RetryAction(
        Loc.Format(RelicsStrings.RunnerEquip, ItemDisplayNames.Resolve(item, string.Empty)),
        () => Equip([armoury, .. Bags], slot, held => held == item),
        () => Equipped(slot) == item,
        Loc.Format(RelicsStrings.RunnerRelicMissing, ItemDisplayNames.Resolve(item, string.Empty)));

    // The game can't hand over equipped items, and a Paladin hands the shield over with the sword.
    private static void AddSwapOut(uint oldWeapon, string job, List<StepAction> actions)
    {
        // Only the Armoury Chest: equipping a weapon from the bags would bind it.
        actions.Add(RetryAction(
            Loc.Format(RelicsStrings.RunnerSwapOutWeapon, ItemDisplayNames.Label([oldWeapon], string.Empty)),
            () => Equip([InventoryType.ArmoryMainHand], MainHand,
                held => held != 0 && held != oldWeapon && EnglishJobs.ForItem(held).Contains(job, StringComparer.OrdinalIgnoreCase)),
            () => Equipped(MainHand) != oldWeapon,
            Loc.Format(RelicsStrings.RunnerNoSpareWeapon, GameText.Job(job))));
        if (string.Equals(job, "PLD", StringComparison.OrdinalIgnoreCase))
        {
            actions.Add(RetryAction(RelicsStrings.RunnerUnequipShield, UnequipOffHand, () => !IsShieldOf(oldWeapon, Equipped(OffHand)), RelicsStrings.RunnerNoRoomForShield));
        }
    }

    // A relic's sword and shield share their item level.
    private static bool IsShieldOf(uint sword, uint shield)
    {
        var items = Svc.Data.GetExcelSheet<Item>();
        return shield != 0 && items.GetRowOrDefault(shield)?.LevelItem.RowId == items.GetRowOrDefault(sword)?.LevelItem.RowId;
    }

    private static unsafe uint Equipped(ushort slot)
    {
        var manager = InventoryManager.Instance();
        var item = manager == null ? null : manager->GetInventorySlot(InventoryType.EquippedItems, slot);
        return item == null ? 0 : item->ItemId;
    }

    // 0 is success; failures are positive codes (IDA 0x14086F620).
    private static unsafe bool Equip(InventoryType[] containers, ushort slot, Func<uint, bool> wanted)
    {
        var manager = InventoryManager.Instance();
        foreach (var type in containers)
        {
            var container = manager == null ? null : manager->GetInventoryContainer(type);
            for (ushort index = 0; container != null && index < container->Size; index++)
            {
                var item = container->GetInventorySlot(index);
                if (item != null && wanted(item->ItemId) && manager->MoveItemSlot(type, index, InventoryType.EquippedItems, slot, true) == 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static unsafe bool UnequipOffHand()
    {
        var manager = InventoryManager.Instance();
        var armoury = manager == null ? null : manager->GetInventoryContainer(InventoryType.ArmoryOffHand);
        for (ushort index = 0; armoury != null && index < armoury->Size; index++)
        {
            var item = armoury->GetInventorySlot(index);
            if (item != null && item->ItemId == 0)
            {
                return manager->MoveItemSlot(InventoryType.EquippedItems, OffHand, InventoryType.ArmoryOffHand, index, true) == 0;
            }
        }

        return false;
    }

    private static int QuestSequence(uint questId) => QuestManager.GetQuestSequence(questId);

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
