using Dalamud.Plugin.Services;
using ECommons.ExcelServices;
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
    private readonly List<ManualStep> chainManual = [];
    private const long SaveIntervalMs = 60_000;
    private long lastSave;
    private ulong runningCharacter;
    private const long FirstTripMs = 5_000;
    private long travelFreeUntil;

    // Right after the player presses a button nothing came before the trip, so it goes at once.
    private long TeleportPause() => Environment.TickCount64 < travelFreeUntil ? 0 : Random.Shared.Next(3_000, 10_001);

    public void OnFrameworkUpdate(IFramework framework)
    {
        if (!Svc.ClientState.IsLoggedIn && !MappingTheRealmIpc.VisitingWorld)
        {
            StopStepRunner();
            JunkCleanup.Forget();
        }

        if (CharacterScope.CurrentContentId is not 0 and var character && character != runningCharacter)
        {
            StopStepRunner();
            JunkCleanup.Forget();
            runningCharacter = character;
        }

        YesAlreadyPause.Set(stepRunner.IsRunning || chainLine is not null || _leavingBell is { Finished: false });
        var wasRunning = stepRunner.IsRunning;
        JunkCleanup.Update(wasRunning || chainLine is not null, stepRunner.Finished);
        stepRunner.Update();
        if (wasRunning && stepRunner.Finished)
        {
            JunkCleanup.Tidy();
        }

        if (wasRunning && stepRunner.FailedAction is { } failed)
        {
            RunnerLog($"Step failed: {failed}: {stepRunner.Error}");
        }

        _leavingBell?.Update();
        if (chainLine is not null && !stepRunner.IsRunning)
        {
            ChainTick();
        }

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

    private void ChainTick()
    {
        if (chainLine is not { } line)
        {
            return;
        }

        var slot = chainSlot;
        var job = line.JobList.ElementAtOrDefault(slot);
        if (chainLastTier is not null)
        {
            chainManual.AddRange(stepRunner.Manual.Where(entry => !chainManual.Contains(entry)));
        }

        InvalidateOwnershipCache();
        var tiers = VisibleTierCount(line);
        var next = CurrentStepTier(line, slot, GetOwnership());
        var move = RelicChain.Next(next, tiers, chainLastTier, chainLastTier is not null && stepRunner.FailedAction is not null,
            chainPrepared || stepRunner.Manual.Any(entry => entry.Kind == ManualKind.OldRelicGone));
        var title = $"{GameText.Name(line.CollectType)} ({GameText.Job(job)})";
        switch (move)
        {
            case ChainMove.Stage:
                chainPrepared = false;
                StartStage(line, line.StepName(next), slot, withTurnIn: true,
                    Loc.Format(RelicsStrings.ChainStage, title, next + 1, tiers, GameText.Name(line.StepName(next))));
                chainLastTier = next;
                break;
            case ChainMove.Prepare:
                chainPrepared = true;
                List<StepAction> actions = [];
                List<ManualStep> manual = [.. chainManual];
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

    private void StartRun(string key, IEnumerable<StepAction> actions, IReadOnlyList<ManualStep> manual)
    {
        if (chainLine is null || chainLastTier is null)
        {
            travelFreeUntil = Environment.TickCount64 + FirstTripMs;
        }

        stepRunner.Start(key, actions, manual);
        RunnerWindow.IsOpen = true;
    }

    private void DrawStepRunner(RelicLine line, string stepName, int slot, string? hint = null)
    {
        if (!StageRunnable(line, stepName, slot) || CurrentStepTier(line, slot, GetOwnership()) != line.Steps.IndexOf(stepName))
        {
            return;
        }

        var job = line.JobList.ElementAtOrDefault(slot);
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
            Widgets.TextWrapped(hint, MutedColor);
        }

        if (stepRunner.IsRunning)
        {
            var thisStage = stepRunner.Key == $"{line.CollectType}|{stepName}|{slot}" || (chainLine == line && chainSlot == slot);
            Widgets.TextWrapped(thisStage ? RelicsStrings.RunnerRunningThisStage : RelicsStrings.RunnerAnotherStepIsRunning, MutedColor);
        }
        else if (wrongJob && gearset < 0)
        {
            Widgets.TextWrapped(Loc.Format(RelicsStrings.RunnerNoGearsetFor, GameText.Job(job)), WarningColor);
        }
    }

    private (bool WrongJob, int Gearset) JobFor(RelicLine line, string stepName, Job job)
    {
        var wrongJob = IsJobBound(line, stepName, line.JobList.IndexOf(job)) && !IsOnJob(job);
        return (wrongJob, wrongJob ? GearsetFor(job) : -1);
    }

    private bool IsJobBound(RelicLine line, string stepName, int slot) =>
        !BuysLucisTool(line, stepName, slot)
        && (catalog.QuestsFor(line.CollectType, stepName) is not null || catalog.TradeFor(line.CollectType, stepName)?.JobBound == true);

    private void StartStage(RelicLine line, string stepName, int slot, bool withTurnIn, string title)
    {
        var job = line.JobList.ElementAtOrDefault(slot);
        var (actions, manual) = TryPlanStep(line, stepName, slot, withTurnIn);
        var (wrongJob, gearset) = JobFor(line, stepName, job);
        if (wrongJob && gearset >= 0)
        {
            actions.Insert(0, SwitchJobAction(job, gearset));
        }

        stepRunnerTitle = title;
        StartRun($"{line.CollectType}|{stepName}|{slot}", actions, manual);
    }

    private (List<StepAction> Actions, List<ManualStep> Manual) TryPlanStep(RelicLine line, string stepName, int slot, bool withTurnIn = true)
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

    private (List<StepAction> Actions, List<ManualStep> Manual) PlanStep(RelicLine line, string stepName, int slot, bool withTurnIn = true)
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
            List<ManualStep> left = [];
            if (withTurnIn)
            {
                PlanBuyTool(line, slot, line.TierCount - 1, MaterialVia.Gil, purchase, left);
            }

            return (purchase, left);
        }

        List<StepAction> buys = [];
        List<GatherTarget> gathers = [];
        List<StepAction> fish = [];
        List<StepAction> farms = [];
        List<StepAction> maps = [];
        Dictionary<(uint Horn, uint Quest), List<(uint Id, string Name)>> occultDrops = [];
        List<(uint Id, string Name, List<uint> Zones)> fateDrops = [];
        var stepItems = GetStepItems(line, stepName, slot).ToList();
        HashSet<uint> materialQuests = [.. stepItems.Where(item => item.Need > item.Owned && !item.IsPrecraft && item.UnlockQuest > 65536u).Select(item => item.UnlockQuest - 65536u)];
        var quests = catalog.QuestsFor(line.CollectType, stepName)?.ForSlot(slot);
        HashSet<uint> dropQuests = [];
        var relicJob = line.JobList.ElementAtOrDefault(slot);
        List<StepAction> dutyDrops = [];
        Dictionary<(uint Horn, uint Quest), List<uint>> alsoDropHere = [];
        // Farming that needs this stage's starting weapon equipped can't run ahead of the stage.
        var farmStep = catalog.FarmFor(line.CollectType, stepName) is { } farm && (withTurnIn || !farm.EquipPrevious) ? farm : null;
        List<StepAction> crafts = [];
        List<ManualStep> manual = [];
        Dictionary<KnightshopperCurrency, List<StepItem>> purchases = [];
        List<StepItem> products = [];

        void AddPurchase(KnightshopperCurrency currency, StepItem item)
        {
            if (!purchases.TryGetValue(currency, out var list))
            {
                purchases[currency] = list = [];
            }

            list.Add(item);
        }

        uint Missing(uint id) => stepName == "Reconditioned" && SandCost.Any(cost => cost.Item == id)
            ? SandCostMissing(id, StepItemRemaining(line, stepName, slot, CrystalSand)) : StepItemRemaining(line, stepName, slot, id);

        // 0: needs no quest. Null: its quest can't be accepted yet, and farming without it would never end.
        uint? DropQuest(StepItem item)
        {
            var quest = item.UnlockQuest > 65536u ? item.UnlockQuest - 65536u : farmStep?.AcceptFirst == true && quests is not null ? UpgradeQuest(quests) : 0;
            return quest == 0 || IsQuestAccepted(quest + 65536u) || (withTurnIn && DropQuestReachable(quest, quests, materialQuests)) ? quest : null;
        }

        foreach (var item in stepItems)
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
                    products.Add(item);
                    break;
                case "gather" when ReducedComponent(line, stepName, slot, itemId) is { } component:
                    var parts = component.Need - (int)GetOnCharacterItemCount(component.Item);
                    gathers.Add(new(component.Item, (uint)parts, $"{parts:N0} × {ItemDisplayNames.Resolve(component.Item)}",
                        () => GetOnCharacterItemCount(component.Item) >= component.Need));
                    break;
                case "gather" when withTurnIn && MissingForTalk() is null && GatherChillIpc.IsReady && GatherChillIpc.CanGather(itemId)
                                   && ExchangeSourceFor(line, stepName, slot, [itemId]) is not null:
                    fish.Add(CollectableGatherAction(line, stepName, slot, itemId));
                    break;
                case "gather" when item.Resolved && GatherChillIpc.IsReady && GatherChillIpc.CanGather(itemId):
                    gathers.Add(new(itemId, remaining, what, () => StepItemRemaining(line, stepName, slot, itemId) == 0));
                    break;
                case "fish" when ExchangeSourceFor(line, stepName, slot, [itemId]) is var (_, collectable):
                    if (withTurnIn && MissingForTalk() is null && WahToolsIpc.IsReady && WahToolsIpc.CanCatch(itemId))
                    {
                        fish.Add(CollectableFishAction(line, stepName, slot, itemId, collectable.MinCollectability));
                        break;
                    }

                    var catchIt = Loc.Format(RelicsStrings.RunnerCatchCollectable, what);
                    manual.Add(WahToolsIpc.IsReady ? catchIt : NeedsPlugin(catchIt, "WahTools"));
                    break;
                case "fish" when item.Resolved && WahToolsIpc.IsReady:
                    fish.Add(FishAction(itemId, remaining, what, () => StepItemRemaining(line, stepName, slot, itemId) == 0));
                    break;
                case "content" when itemId == Alexandrite && slot < line.JobList.Count:
                    PlanAlexandrite(item, line.JobList[slot], () => StepItemRemaining(line, stepName, slot, itemId) == 0,
                        IsQuestDone(MapExchangeQuest + 65536u) ? farms : maps, manual);
                    break;
                case "content" when farmStep is not null && PickDropDuty(itemId, relicJob) is not null && DropQuest(item) is { } dutyQuest:
                    dropQuests.Add(dutyQuest);
                    var elsewhere = catalog.Farming!.Occult.TryGetValue(itemId, out var fallback) && OccultPluginMissing(fallback) is null;
                    dutyDrops.Add(DropDutyAction(itemId, item.Name, relicJob, () => StepItemRemaining(line, stepName, slot, itemId), elsewhere));
                    if (elsewhere)
                    {
                        occultDrops.TryAdd((fallback!.Territory, fallback.Quest), []);
                        occultDrops[(fallback.Territory, fallback.Quest)].Add((itemId, item.Name));
                    }

                    break;
                case "content" when farmStep is not null && catalog.Farming!.Items.TryGetValue(itemId, out var fateItem)
                                   && BossModIpc.IsReady && MappingTheRealmIpc.IsReady && DropQuest(item) is { } fateQuest:
                    dropQuests.Add(fateQuest);
                    fateDrops.Add((itemId, item.Name, fateItem.Zones));
                    if (catalog.Farming!.Occult.TryGetValue(itemId, out var here))
                    {
                        alsoDropHere.TryAdd((here.Territory, here.Quest), []);
                        alsoDropHere[(here.Territory, here.Quest)].Add(itemId);
                    }

                    break;
                case "content" when catalog.Farming!.Occult.TryGetValue(itemId, out var occult) && OccultPluginMissing(occult) is null
                                   && OccultQuestReachable(occult.Quest, withTurnIn ? quests : null):
                    if (!occultDrops.TryGetValue((occult.Territory, occult.Quest), out var drops))
                    {
                        occultDrops[(occult.Territory, occult.Quest)] = drops = [];
                    }

                    drops.Add((itemId, item.Name));
                    break;
                case "buy" when !withTurnIn && item.ShopQuest != 0 && !IsQuestDone(item.ShopQuest) && KnightshopperIpc.CurrencyOf(item.ObtainVia) is not null:
                    break;
                case "buy" when item.Resolved && KnightshopperIpc.IsReady && KnightshopperIpc.CurrencyOf(item.ObtainVia) is { } currency:
                    AddPurchase(currency, item);
                    break;
                case "trade" when itemId == CrystalSand && withTurnIn && CanTradeSand:
                    foreach (var cost in SandPurchases(remaining))
                    {
                        AddPurchase(KnightshopperCurrency.Tomestone, cost);
                    }

                    break;
                default:
                    var plugin = item.Obtain switch
                    {
                        "gather" when !GatherChillIpc.IsReady => "Gather & Chill",
                        "fish" when !WahToolsIpc.IsReady => "WahTools",
                        "content" when catalog.Farming!.Occult.TryGetValue(itemId, out var occult) => OccultPluginMissing(occult)
                            ?? Loc.Format(RelicsStrings.RunnerQuestNotUnlocked, QuestName(occult.Quest - 65536u)),
                        "content" when farmStep is not null && catalog.Farming!.Items.ContainsKey(itemId) =>
                            !BossModIpc.IsReady ? "Boss Mod" : !MappingTheRealmIpc.IsReady ? "MappingTheRealm" : !QuestionableIpc.IsReady ? "Questionable" : null,
                        "content" when farmStep is not null && catalog.Farming!.Duties.ContainsKey(itemId) && !AutoDutyIpc.IsReady => "AutoDuty",
                        "buy" when !KnightshopperIpc.IsReady && KnightshopperIpc.CurrencyOf(item.ObtainVia) is not null => "Knightshopper",
                        _ => null,
                    };
                    var task = item.Obtain == "buy" && item.ObtainVia is { } via
                        ? Loc.Format(RelicsStrings.RunnerManualBuy, what, MaterialObtain.Name(via))
                        : Loc.Format(RelicsStrings.RunnerManualGet, what);
                    manual.Add(plugin is null ? task : NeedsPlugin(task, plugin));
                    break;
            }
        }

        dropQuests.Remove(0);
        farms.AddRange(dropQuests.Select(quest => AcceptQuestAction(quest, !materialQuests.Contains(quest))));
        farms.AddRange(dutyDrops.Select(NeedsBagSpace));
        foreach (var ((horn, quest), drops) in occultDrops)
        {
            if (!AddFarmGearset(farms, manual, out var gearBack))
            {
                continue;
            }

            uint[] ids = [.. drops.Select(drop => drop.Id)];
            farms.Add(NeedsBagSpace(OccultAction(horn, quest, [.. ids, .. alsoDropHere.GetValueOrDefault((horn, quest)) ?? []], string.Join(", ", drops.Select(drop => drop.Name)),
                () => ids.All(id => StepItemRemaining(line, stepName, slot, id) == 0))));
            if (gearBack is not null)
            {
                farms.Add(gearBack);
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
                .SelectMany(item => catalog.Farming!.Items[item.ItemId].Zones.Select(zone => (item.Name, zone)))];
            farms.Add(NeedsBagSpace(FarmAction(fateDrops.Count == 1 ? fateDrops[0].Name : GameText.Name(stepName), all, ZonesLeft)));
        }

        foreach (var (currency, items) in purchases)
        {
            if (currency == KnightshopperCurrency.Tomestone)
            {
                PlanTomestonePurchase(items, Missing, buys, manual);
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
                Dictionary<uint, int> listed = [];
                foreach (var item in GetStepItems(line, stepName, slot).Where(item => item.ItemId != 0 && item.Depth > 0))
                {
                    var bags = GetOnCharacterItemCount(item.ItemId);
                    listed[item.ItemId] = (int)(Math.Max(item.IsPrecraft ? Math.Min(item.Need, item.Owned) : item.Need, bags) - bags);
                }

                var job = CraftJob(line, slot);
                manual.AddRange(MissingForCraft(CraftMaterials(CraftTargets(line, stepName, slot), job, itemId => listed.GetValueOrDefault(itemId)))
                    .Select(what => new ManualStep(Loc.Format(RelicsStrings.RunnerManualGet, what))));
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
                    manual.Add((!isTools || slot <= 7) && !ArtisanIpc.SupportsRelicToolLists ? NeedsPlugin(task, "Artisan") : task);
                }
            }
        }

        List<StepAction> restock = [];
        AddRestock(() => PlanRestock(Wanted(line, stepName, slot, GetStepItems(line, stepName, slot))), restock, manual);

        List<StepAction> melds = [];
        if (ZodiacMelding(line, stepName, slot) is var (weapon, materia))
        {
            if (!CanMeld(weapon))
            {
                manual.Add(Loc.Format(RelicsStrings.RunnerMeldMateria, $"{materia.Need:N0} × {materia.Name}", ItemDisplayNames.Resolve(weapon)));
            }
            else if (manual.Count == 0)
            {
                melds.Add(MeldAction(weapon, materia.ItemId, (int)materia.Need));
            }
        }

        var trade = catalog.TradeFor(line.CollectType, stepName);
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
        else if (trade is not null && slot < trade.Slots.Count && (quests is null || PlanPrerequisites(quests, [], materialQuests, unlock, handIns, manual, stepName, line.RelicId(slot, line.Steps.IndexOf(stepName) - 1), line.JobList.ElementAtOrDefault(slot)))
            && (quests is null || PlanItemQuests(quests, 0, turnIn, manual)))
        {
            turnIn.AddRange(maps);
            PlanTrade(line, stepName, slot, trade, turnIn, manual);
        }

        if (ending.Hold(withTurnIn, materialsMissing))
        {
            manual.Add(new(RelicsStrings.RunnerTurnInAfterMaterials, Kind: ManualKind.TurnInAfterMaterials));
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

        List<StepAction> tool = [];
        if (gathers.Count + fish.Count > 0 && slot < line.JobList.Count && line.JobList[slot] is Job.MIN or Job.BTN or Job.FSH
            && GathersWithPreviousTool(line, stepName))
        {
            if (oldRelicStored || !withTurnIn)
            {
                gathers.Clear();
                fish.Clear();
            }
            else
            {
                tool.Add(EquipRelicAction(line.RelicId(slot, line.Steps.IndexOf(stepName) - 1)));
            }
        }

        List<StepAction> jobBack = [];
        if (handIns.Count + turnIn.Count > 0 && gathers.Count + fish.Count + crafts.Count + dutyDrops.Count + occultDrops.Count > 0 && slot < line.JobList.Count
            && IsJobBound(line, stepName, slot) && GearsetFor(line.JobList[slot]) is var set and >= 0)
        {
            jobBack.Add(SwitchJobAction(line.JobList[slot], set));
        }

        return ([.. fetchOld, .. unlock, .. buys, .. tool, .. GatherActions(gathers), .. fish, .. farms, .. restock, .. crafts, .. melds, .. jobBack, .. handIns, .. turnIn], manual);
    }

    // The weapon is worn to accept these quests and for the duties; it only comes off for the hand-in (sequence 255).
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

    private void PlanUpgradeQuests(
        RelicLine line, string stepName, int slot, StepQuests quests, IReadOnlySet<uint> materialQuests,
        List<StepAction> unlock, List<StepAction> handIns, List<StepAction> turnIn, List<ManualStep> manual)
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

            if (toolLine is not null && line.Steps.IndexOf(stepName) == 0)
            {
                PlanBuyTool(line, slot, 0, toolLine.BaseToolCurrency, turnIn, manual);
                return;
            }

            manual.Add(RelicsStrings.RunnerTradeForWeapon);
            return;
        }

        if (LucisToolShortcut.Applies(line) && slot < line.JobList.Count && JobLevel(line.JobList[slot]) < LucisToolShortcut.QuestLevel)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerLevelClass, GameText.Job(line.JobList[slot]), LucisToolShortcut.QuestLevel));
            return;
        }

        // The first quest of these tool lines gives a coffer, not the tool: it counts as done once completed.
        var coffer = line.Steps.IndexOf(stepName) == 0 && ToolLines.TryGetValue(line.CollectType, out var coffered) ? coffered.Coffer : 0u;
        var givesCoffer = coffer != 0;

        if (!QuestionableIpc.IsReady)
        {
            manual.Add(NeedsPlugin(Loc.Format(RelicsStrings.RunnerDoQuest, QuestName(upgrade)), "Questionable"));
            return;
        }

        if (line.CollectType == "Phantom Weapons" && stepName == "Umbrae" && IsQuestAccepted(PhantomProgress.AetherQuest)
            && (PhantomProgress.Aether() is not { } aether || aether.Any(value => value < PhantomProgress.FullAether)))
        {
            manual.Add(RelicsStrings.PhantomFillAetherwells);
            return;
        }

        if (!PlanPrerequisites(quests, [upgrade], materialQuests, unlock, handIns, manual, stepName, line.RelicId(slot, line.Steps.IndexOf(stepName) - 1), line.JobList.ElementAtOrDefault(slot)))
        {
            return;
        }

        var tier = line.Steps.IndexOf(stepName);
        var job = line.JobList.ElementAtOrDefault(slot);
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

        if (!PlanItemQuests(quests, upgrade, turnIn, manual))
        {
            return;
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
                turnIn.Add(GrindAction(RelicsStrings.RunnerGrindDensity, weapon, job, () => AnimaProgress.Density() ?? 0, DensityFull, (_, _) => true,
                    () => Loc.Format(RelicsStrings.AnimaDensity, Math.Min(AnimaProgress.Density() ?? 0, AnimaProgress.FullDensity), AnimaProgress.FullDensity), duty: AnimaDensityDuty));
            }
        }

        if (line.CollectType == "Anima Weapons" && stepName == "Reconditioned" && QuestSequence(upgrade) < byte.MaxValue
            && !PlanAnimaGrowth(line, stepName, slot, turnIn, manual))
        {
            return;
        }

        if (line.CollectType == "Anima Weapons" && stepName == "Animated")
        {
            if (MissingForTalk() is { } missing)
            {
                manual.Add(NeedsPlugin(Loc.Format(RelicsStrings.RunnerTradeFor, ItemDisplayNames.Resolve(Nodules[0])), missing));
                return;
            }

            PlanNodules(upgrade, turnIn);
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

        turnIn.Add(PickingStats(QuestAction(upgrade, RelicsStrings.RunnerTurnInQuest,
            () => StepDoneNow(line, slot, tier) || (givesCoffer && IsQuestDone(upgrade + 65536u))), line.RelicId(slot, tier)));
        if (givesCoffer)
        {
            manual.Add(Loc.Format(RelicsStrings.OpenToolCoffer, ItemDisplayNames.Resolve(coffer)));
        }
    }

    private bool PlanItemQuests(StepQuests quests, uint upgrade, List<StepAction> turnIn, List<ManualStep> manual)
    {
        foreach (var itemQuest in quests.ItemQuests.Where(entry => GetOnCharacterItemCount(entry.Item) == 0))
        {
            if (!QuestionableIpc.IsReady)
            {
                manual.Add(NeedsPlugin(Loc.Format(RelicsStrings.RunnerDoQuest, QuestName(itemQuest.Quest)), "Questionable"));
                return false;
            }

            if (!QuestionableIpc.HasPath(itemQuest.Quest))
            {
                manual.Add(Loc.Format(RelicsStrings.RunnerQuestHasNoPath, QuestName(itemQuest.Quest)));
                return false;
            }

            bool Held() => GetOnCharacterItemCount(itemQuest.Item) > 0;
            if (itemQuest.FromSequence > 0)
            {
                if (QuestSequence(upgrade) > itemQuest.FromSequence)
                {
                    continue;
                }

                turnIn.Add(QuestAction(upgrade, RelicsStrings.RunnerDoQuest, () => Held() || QuestSequence(upgrade) >= itemQuest.FromSequence, true));
            }

            turnIn.Add(QuestAction(itemQuest.Quest, RelicsStrings.RunnerDoQuest, Held));
        }

        return true;
    }

    private bool BuysLucisTool(RelicLine line, string stepName, int slot) =>
        LucisToolShortcut.Applies(line) && slot >= 0 && LucisToolShortcut.IsUnlocked(line, GetOwnership(), slot)
        && (stepName != line.StepName(0)
            || catalog.QuestsFor(line.CollectType, stepName)?.ForSlot(slot).OneTime.All(id => IsQuestDone(id + 65536u)) == true);

    private void PlanBuyTool(RelicLine line, int slot, int tier, MaterialVia via, List<StepAction> actions, List<ManualStep> manual)
    {
        var tool = line.RelicId(slot, tier);
        var name = ItemDisplayNames.Resolve(tool);
        if (!KnightshopperIpc.IsReady || KnightshopperIpc.CurrencyOf(via) is not { } currency)
        {
            manual.Add(NeedsPlugin(Loc.Format(RelicsStrings.RunnerManualBuy, name, MaterialObtain.Name(via)), "Knightshopper"));
            return;
        }

        actions.Add(KnightshopperAction(
            Loc.Format(RelicsStrings.RunnerBuy, name, KnightshopperIpc.CurrencyLabel(currency)),
            currency,
            () => [(tool, GetOnCharacterItemCount(tool) + 1)],
            () => StepDoneNow(line, slot, tier)));
    }

    private void PlanTrade(RelicLine line, string stepName, int slot, StepTrade trade, List<StepAction> turnIn, List<ManualStep> manual)
    {
        var missing = MissingForTalk();
        if (missing is not null)
        {
            manual.Add(NeedsPlugin(Loc.Format(RelicsStrings.RunnerTradeFor, ItemDisplayNames.Resolve(trade.Slots[slot].Item)), missing));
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

        turnIn.Add(PickingStats(TradeAction(trade, new(entry.Shop, entry.Item), () => StepDoneNow(line, slot, tier)), entry.Item));
    }

    private void PlanTalk(RelicLine line, string stepName, int slot, StepTrade trade, List<StepTalk> talks, List<StepAction> turnIn, List<ManualStep> manual)
    {
        var tier = line.Steps.IndexOf(stepName);
        var from = line.RelicId(slot, tier - 1);
        var job = line.JobList.ElementAtOrDefault(slot);
        if (stepName == "Animus" && !AllBooksComplete(from))
        {
            PlanHuntSettings(manual);
            turnIn.Add(BooksAction(from, job));
        }

        if (stepName == "Novus" && !PlanScrolls(line, slot, turnIn, manual))
        {
            return;
        }

        var talk = talks[^1];
        // A Paladin's Holy Shield Novus carries its own light, so it is soulglazed and worn too.
        if (talks.Count > 1)
        {
            var shield = job == Job.PLD ? HolyShieldNovus : 0u;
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
                    LightFull, (_, _) => true, () => LightText(from, shield), shield));
            }
        }

        if (stepName == "Zeta" && ZodiacProgress.Mahatma(from) is not { Complete: true })
        {
            turnIn.Add(GrindAction(RelicsStrings.RunnerGrindMahatma, from, job, () => (MahatmaProgress(from) * 1_000) + (int)Math.Min(PoeticsHeld(), PoeticsPerMahatma),
                () => ZodiacProgress.Mahatma(from) is { Complete: true }, MahatmaReady(from, job), () => MahatmaText(from), mahatma: true));
        }

        AddSwapOut(from, job, turnIn);
        turnIn.Add(TalkAction(trade, talk, from, () => StepDoneNow(line, slot, tier), line.RelicId(slot, tier)) with
        {
            Label = Loc.Format(RelicsStrings.RunnerTradeFor, ItemDisplayNames.Resolve(line.RelicId(slot, tier))),
        });
        if (stepName == "Animus" && from == CurtanaAtma)
        {
            turnIn.Add(TalkAction(trade, talk, HolyShieldAtma, () => GetOnCharacterItemCount(HolyShieldAtma) == 0) with
            {
                Label = Loc.Format(RelicsStrings.RunnerTradeFor, ItemDisplayNames.Resolve(HolyShieldAnimus)),
            });
        }
    }

    // The game refuses these unless the relic of the stage before is equipped (their quest texts, SYSTEM_000_000 and 001).
    private static readonly Dictionary<uint, string> WornRelicQuests = new()
    {
        [1435] = "Atma", // Up in Arms
        [1436] = "Animus", // Trials of the Braves
        [1462] = "Novus", // Celestial Radiance
        [1464] = "Novus", // Star Light, Star Bright
        [206] = "Nexus", // Mmmmmm, Soulglazed Relics
        [356] = "Zodiac", // Wherefore Art Thou, Zodiac
        [560] = "Zeta", // Rise and Shine
    };

    private bool PlanPrerequisites(
        StepQuests quests, IReadOnlyCollection<uint> skip, IReadOnlySet<uint> materialQuests, List<StepAction> unlock, List<StepAction> handIns, List<ManualStep> manual,
        string stepName = "", uint worn = 0, Job job = default)
    {
        var target = unlock;
        if (quests.MainScenario.FirstOrDefault(id => !IsQuestDone(id + 65536u)) is var gate and not 0)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerFinishMainScenario, QuestName(gate)));
            return false;
        }

        foreach (var questId in OpenPrerequisites(quests).Where(id => !skip.Contains(id)))
        {
            if (!QuestionableIpc.IsReady)
            {
                manual.Add(NeedsPlugin(Loc.Format(RelicsStrings.RunnerDoQuest, QuestName(questId)), "Questionable"));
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

            if (worn != 0 && WornRelicQuests.GetValueOrDefault(questId) == stepName)
            {
                AddWear(worn, job, target);
            }

            target.Add(QuestAction(questId, RelicsStrings.RunnerDoQuest, () => IsQuestDone(questId + 65536u)));
        }

        return true;
    }

    private static string? OccultPluginMissing(OccultFarmItem occult) =>
        !BocchiIpc.IsReady ? "BOCCHI"
        : MissingForTalk() is { } missing ? missing
        : !QuestionableIpc.IsReady && !QuestManager.IsQuestComplete(occult.Quest) && !IsQuestAccepted(occult.Quest) ? "Questionable"
        : null;

    private bool OccultQuestReachable(uint quest, StepQuests? quests)
    {
        var questId = quest - 65536u;
        return IsQuestAccepted(quest) || QuestionableIpc.CanStart(questId)
               || (quests is not null && OpenPrerequisites(quests).TakeWhile(id => id != questId).Any());
    }

    // A class quest chain has one route for characters who started as that class and one for everyone else; only one can be done.
    private static List<uint> OpenPrerequisites(StepQuests quests) => QuestRoute.StillNeeded(
        quests.Prerequisites, quests.OneTime.Concat(quests.Repeatable), QuestLinks, id => IsQuestDone(id + 65536u), QuestionableIpc.CanStart);

    private static (IReadOnlyList<uint> Before, bool AnyOne) QuestLinks(uint questId) =>
        Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Quest>().GetRowOrDefault(questId + 65536u) is { } quest
            ? ([.. quest.PreviousQuest.Where(before => before.RowId != 0).Select(before => before.RowId - 65536u)], quest.PreviousQuestJoin == AnyPreviousQuest)
            : ([], false);

    private const byte AnyPreviousQuest = 2;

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
