using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Genesis;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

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
        YesAlreadyPause.Set(stepRunner.IsRunning || chainLine is not null || _leavingBell is { Finished: false });
        var wasRunning = stepRunner.IsRunning;
        JunkCleanup.Update(wasRunning || chainLine is not null);
        stepRunner.Update();
        if (wasRunning && stepRunner.FailedAction is { } failed)
        {
            RunnerLog($"Step failed: {failed}: {stepRunner.Error}");
        }

        TextAdvanceIpc.Update();
        _leavingBell?.Update();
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
        var move = RelicChain.Next(next, tiers, chainLastTier, chainLastTier is not null && stepRunner.FailedAction is not null,
            chainPrepared || stepRunner.Manual.Contains(RelicsStrings.RunnerOldRelicGoneStops));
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
            if (Widgets.PrimaryButton(RelicsStrings.DoThisStep + "##runner_start"))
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
        var wrongJob = IsJobBound(line, stepName, line.JobList.IndexOf(job ?? string.Empty)) && !IsOnJob(job);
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
        List<(uint Id, string Name, List<uint> Zones)> fateDrops = [];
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
                    gathers.Add(GatherAction(itemId, remaining, what, () => StepItemRemaining(line, stepName, slot, itemId) == 0));
                    break;
                case "fish" when ExchangeSourceFor(line, stepName, slot, [itemId]) is not null:
                    manual.Add(Loc.Format(RelicsStrings.RunnerCatchCollectable, what));
                    break;
                case "fish" when item.Resolved && WahToolsIpc.IsReady:
                    fish.Add(FishAction(itemId, remaining, what, () => StepItemRemaining(line, stepName, slot, itemId) == 0));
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
                    fateDrops.Add((itemId, item.Name, farmItem.Zones));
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

        if (fateDrops.Count > 0)
        {
            IReadOnlyList<uint> ZonesLeft()
            {
                InvalidateOwnedCountCache();
                var missing = GetStepItems(line, stepName, slot).Where(item => item.Need > item.Owned).Select(item => item.ItemId).ToHashSet();
                return [.. fateDrops.Where(drop => missing.Contains(drop.Id)).SelectMany(drop => drop.Zones).Distinct()];
            }

            (string Name, uint Zone)[] all = [.. GetStepItems(line, stepName, slot).Where(item => catalog.Farming!.Items.ContainsKey(item.ItemId))
                .Select(item => (item.Name, catalog.Farming!.Items[item.ItemId].Zones[0]))];
            farms.Add(NeedsBagSpace(FarmAction(all.Length == 1 ? all[0].Name : GameText.Name(stepName), all, ZonesLeft)));
        }

        foreach (var ((horn, quest), drops) in occultDrops)
        {
            uint[] ids = [.. drops.Select(drop => drop.Id)];
            farms.Add(NeedsBagSpace(OccultAction(horn, quest, ids, string.Join(", ", drops.Select(drop => drop.Name)),
                () => ids.All(id => StepItemRemaining(line, stepName, slot, id) == 0))));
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
            var craftSlot = isTools || ArtisanIpc.IsPerJobStep(stepName) ? slot : ArtisanIpc.AllClassesSlot;
            uint[] productIds = [.. products.Select(item => item.ItemId)];
            if ((!isTools || slot <= 7) && ArtisanIpc.TryGetRelicToolListId(stepName, craftSlot, out _))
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
                    () => ArtisanIpc.TryStartRelicToolList(stepName, craftSlot, out var error) ? null : error,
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

        var trade = catalog.TradeFor(line.CollectType, stepName);
        // Phantom: a stage's one-time quest gives its first weapon; later jobs trade at the NPC.
        var byQuest = quests is not null && (trade is null || quests.OneTime.Any(id => !IsQuestDone(id + 65536u)));
        List<StepAction> fetchOld = [];
        var oldRelicStored = withTurnIn && !PlanOldRelic(line, slot, line.Steps.IndexOf(stepName), byQuest ? UpgradeQuest(quests!) : 0, byQuest ? null : trade, fetchOld, manual);

        // Materials no plugin can get (Bozja drops) would make the turn-in stop halfway.
        var materialsMissing = manual.Count > 0;
        TurnInPlan ending = new();
        var (unlock, handIns, turnIn) = (ending.Unlock, ending.HandIns, ending.TurnIn);
        if (byQuest)
        {
            PlanUpgradeQuests(line, stepName, slot, quests!, materialQuests, unlock, handIns, turnIn, manual);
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
            if (oldRelicStored)
            {
                farms.Clear();
            }
            else
            {
                farms.Insert(0, EquipRelicAction(line.RelicId(slot, tier - 1)));
            }
        }

        if (gathers.Count + fish.Count > 0 && slot < line.JobList.Count && line.JobList[slot] is "MIN" or "BTN" or "FSH"
            && ToolLines.TryGetValue(line.CollectType, out var toolLine) && toolLine.EquipToGatherFrom is { } from
            && line.Steps.IndexOf(stepName) is var toolTier and > 0 && toolTier >= line.Steps.IndexOf(from))
        {
            if (oldRelicStored)
            {
                gathers.Clear();
                fish.Clear();
            }
            else
            {
                (gathers.Count > 0 ? gathers : fish).Insert(0, EquipRelicAction(line.RelicId(slot, toolTier - 1)));
            }
        }

        // Gathering and crafting change the job the player started on.
        List<StepAction> jobBack = [];
        if (handIns.Count + turnIn.Count > 0 && gathers.Count + fish.Count + crafts.Count > 0 && slot < line.JobList.Count
            && IsJobBound(line, stepName, slot) && GearsetFor(line.JobList[slot]) is var set and >= 0)
        {
            jobBack.Add(SwitchJobAction(line.JobList[slot], set));
        }

        return ([.. fetchOld, .. unlock, .. buys, .. gathers, .. fish, .. farms, .. restock, .. crafts, .. jobBack, .. handIns, .. turnIn], manual);
    }

    // Quest texts: the weapon is worn to accept these quests and for the duties, and only comes off for the hand-in (sequence 255).
    private static readonly Dictionary<string, (byte WornUntil, byte DutiesUntil)> AnimaQuests = new(StringComparer.Ordinal)
    {
        ["Awoken"] = (255, 13),
        ["Anima"] = (1, 0),
        ["Sharpened"] = (1, 0),
        ["Complete"] = (1, 2),
        ["Lux"] = (255, 5),
    };

    private static readonly GrindDuty AnimaDensityDuty = new(190, 584, 60, RaidContentType); // Alexander - The Eyes of the Creator (Savage)

    private uint UpgradeQuest(StepQuests quests) =>
        quests.OneTime.FirstOrDefault(id => !IsQuestDone(id + 65536u)) is var oneTime and not 0 ? oneTime : quests.Repeatable.FirstOrDefault();

    // Earlier quests come first; the one-time quest makes the first weapon of a step, later jobs use the repeatable ones, in order.
    private void PlanUpgradeQuests(
        RelicLine line, string stepName, int slot, StepQuests quests, IReadOnlySet<uint> materialQuests,
        List<StepAction> unlock, List<StepAction> handIns, List<StepAction> turnIn, List<string> manual)
    {
        var upgrade = UpgradeQuest(quests);
        if (upgrade == 0)
        {
            ToolLines.TryGetValue(line.CollectType, out var toolLine);
            if (toolLine is not null && GetOnCharacterItemCount(toolLine.Coffer) > 0)
            {
                manual.Add(Loc.Format(RelicsStrings.OpenToolCoffer, ItemDisplayNames.Resolve(toolLine.Coffer)));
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

        // Questionable can't run the roulettes that fill the aetherwells.
        if (line.CollectType == "Phantom Weapons" && stepName == "Umbrae" && IsQuestAccepted(PhantomProgress.AetherQuest)
            && (PhantomProgress.Aether() is not { } aether || aether.Any(value => value < PhantomProgress.FullAether)))
        {
            manual.Add(RelicsStrings.PhantomFillAetherwells);
            return;
        }

        if (!PlanPrerequisites(quests, [upgrade], materialQuests, unlock, handIns, manual))
        {
            return;
        }

        var tier = line.Steps.IndexOf(stepName);
        var job = slot < line.JobList.Count ? line.JobList[slot] : string.Empty;
        if (line.CollectType == "Anima Weapons" && tier > 0 && AnimaQuests.TryGetValue(stepName, out var anima) && QuestionableIpc.HasPath(upgrade))
        {
            if (QuestSequence(upgrade) < anima.DutiesUntil && !QuestionableIpc.RunsDuties())
            {
                manual.Add(Loc.Format(RelicsStrings.QuestionableDutiesOff, QuestName(upgrade)));
                return;
            }

            if (QuestSequence(upgrade) < anima.WornUntil)
            {
                AddWear(line.RelicId(slot, tier - 1), job, turnIn);
                turnIn.Add(QuestAction(upgrade, RelicsStrings.RunnerDoQuest, () => QuestSequence(upgrade) >= anima.WornUntil, true));
            }
        }

        foreach (var itemQuest in quests.ItemQuests.Where(entry => GetOnCharacterItemCount(entry.Item) == 0))
        {
            if (!QuestionableIpc.HasPath(itemQuest.Quest))
            {
                manual.Add(Loc.Format(RelicsStrings.RunnerQuestHasNoPath, QuestName(itemQuest.Quest)));
                return;
            }

            bool Held() => GetOnCharacterItemCount(itemQuest.Item) > 0;
            if (itemQuest.FromSequence > 0)
            {
                // Handed over already once the upgrade quest is past the step that takes it.
                if (QuestSequence(upgrade) > itemQuest.FromSequence)
                {
                    continue;
                }

                turnIn.Add(QuestAction(upgrade, RelicsStrings.RunnerDoQuest, () => Held() || QuestSequence(upgrade) >= itemQuest.FromSequence, true));
            }

            turnIn.Add(QuestAction(itemQuest.Quest, RelicsStrings.RunnerDoQuest, Held));
        }

        if (!QuestionableIpc.HasPath(upgrade))
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerQuestHasNoPath, QuestName(upgrade)));
            return;
        }

        // Questionable waits forever on the density, so it only goes on once that is full.
        if (line.CollectType == "Anima Weapons" && stepName == "Complete" && quests.ItemQuests is [{ } soulstone, ..])
        {
            bool Transferring() => QuestSequence(upgrade) > soulstone.FromSequence;
            bool DensityFull() => Transferring() && AnimaProgress.Density() is null or >= AnimaProgress.FullDensity;
            if (!DensityFull())
            {
                turnIn.Add(QuestAction(upgrade, RelicsStrings.RunnerDoQuest, Transferring, true));
                if (!IsDutyUnlocked(AnimaDensityDuty.Content) || !AutoDutyIpc.HasPath(AnimaDensityDuty.Territory))
                {
                    manual.Add(Loc.Format(RelicsStrings.AnimaFillDensity, Transferring() ? AnimaProgress.Density() ?? 0 : 0, AnimaProgress.FullDensity));
                    return;
                }

                var weapon = line.RelicId(slot, tier - 1);
                AddWear(weapon, job, turnIn);
                turnIn.Add(GrindAction(RelicsStrings.RunnerGrindDensity, weapon, job, () => AnimaProgress.Density() ?? 0, DensityFull, (_, _) => true, duty: AnimaDensityDuty));
            }
        }

        if (tier > 0 && stepName == "Zodiac")
        {
            // His Dark Materia is only accepted and continued with the Nexus weapon equipped.
            AddWear(line.RelicId(slot, tier - 1), job, turnIn);
        }
        else if (tier > 0 && slot < line.JobList.Count)
        {
            AddSwapOut(line.RelicId(slot, tier - 1), line.JobList[slot], turnIn);
        }

        turnIn.Add(QuestAction(upgrade, RelicsStrings.RunnerTurnInQuest,
            () => StepDoneNow(line, slot, tier) || (givesCoffer && IsQuestDone(upgrade + 65536u))));
        if (givesCoffer)
        {
            manual.Add(Loc.Format(RelicsStrings.OpenToolCoffer, ItemDisplayNames.Resolve(coffer)));
        }
    }

    private bool BuysLucisTool(RelicLine line, string stepName, int slot) =>
        LucisToolShortcut.Applies(line) && slot >= 0 && LucisToolShortcut.IsUnlocked(line, GetOwnership(), slot)
        && (stepName != line.StepName(0)
            || catalog.QuestsFor(line.CollectType, stepName)?.ForSlot(slot).OneTime.All(id => IsQuestDone(id + 65536u)) == true);

    private void PlanBuyTool(RelicLine line, int slot, int tier, string currencyName, List<StepAction> actions, List<string> manual)
    {
        var tool = line.RelicId(slot, tier);
        var name = ItemDisplayNames.Resolve(tool);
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
        var missing = MissingForTalk();
        if (missing is not null)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, Loc.Format(RelicsStrings.RunnerTradeFor, ItemDisplayNames.Resolve(trade.Slots[slot].Item)), missing));
            return;
        }

        if (trade.Talks is { Count: > 0 } talks)
        {
            PlanTalk(line, stepName, slot, trade, talks, turnIn, manual);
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
        // The books run first, then the Jalzahn trade below; the runner stops before the trade if books are left.
        if (stepName == "Animus" && !ZodiacProgress.BooksComplete(from))
        {
            PlanHuntSettings(manual);
            turnIn.Add(BooksAction(from, job));
        }

        if (stepName == "Animus" && from == CurtanaAtma && !ZodiacProgress.BooksComplete(HolyShieldAtma))
        {
            manual.Add(RelicsStrings.ZodiacShieldBooks);
            return;
        }

        if (stepName == "Novus" && !PlanScrolls(line, slot, turnIn, manual))
        {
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

    // Questionable is only needed to accept the quest the drops depend on.
    private static string? OccultPluginMissing(OccultFarmItem occult) =>
        !BocchiIpc.IsReady ? "BOCCHI"
        : MissingForTalk() is { } missing ? missing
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
