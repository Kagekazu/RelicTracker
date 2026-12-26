using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Utility;
using ECommons;
using ECommons.ExcelServices;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Genesis;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Occult;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const uint NorthHorn = 1346;
    private const uint NorthHornCamp = 5571;
    private const uint NorthHornQuest = 71047;
    private const uint SilverObol = 51975;
    private const uint GoldObol = 51976;
    private const uint FinalFinalFixative = 51978;
    private const uint NorthHornAntiquarian = 1059485;
    private const uint NorthHornArmorer = 1059483;
    private const uint GoldFixativeShop = 1771029;
    private const uint ReturnGeneralAction = 8;
    private const uint ReturnQuestion = 197;
    private const int OccultLevel = 100;
    private const uint HighQualityOffset = 1_000_000;
    private const long CampReturnMs = 2 * 60_000;
    private const long LeaveShopMs = 10_000;
    private static readonly uint[] PhantomUpgradeShops = [0, 1771031, 1771032, 1771033];
    private static readonly uint[] ArcanautSwapShops = [0, 1771034, 1771035];
    private static readonly (ushort Slot, InventoryType Armoury)[] ArmorSlots =
    [
        (2, InventoryType.ArmoryHead), (3, InventoryType.ArmoryBody), (4, InventoryType.ArmoryHands), (6, InventoryType.ArmoryLegs), (7, InventoryType.ArmoryFeets),
    ];

    private sealed record ArmorRun(ArmorSet Vision, ArmorSet? Arcanauts, int Role, int Target, HashSet<int> Finished, HashSet<int> Stored)
    {
        public bool GoldRefused { get; set; }

        public uint Piece(int slot, int tier) => PieceOf(Vision, slot, tier);

        public uint Arcanaut(int slot, int tier) => Arcanauts is null ? 0 : PieceOf(Arcanauts, slot, tier);

        private uint PieceOf(ArmorSet set, int slot, int tier) =>
            set.Tiers.ElementAtOrDefault(tier)?.PieceIds.ElementAtOrDefault((Role * ArmorCostCalculator.PiecesPerSet) + slot) ?? 0;
    }

    private void DrawArmorRunner(ArmorLine line, ArmorSet set, int tier, RelicOwnership ownership)
    {
        if (set.Name != ArmorCostCalculator.PhantomVisionSet || FirstIncompleteArmorTier(set, ownership, armorGroup) != tier)
        {
            return;
        }

        ImGui.Spacing();
        DrawArmorFarmGearset();
        using (ImRaii.Disabled(stepRunner.IsRunning || armorGroup is null))
        {
            if (Widgets.PrimaryButton(RelicsStrings.DoThisStep + "##armor_step"))
            {
                StartArmor(line, set, armorGroup!.Value, tier);
            }

            var last = set.Tiers.Count - 1;
            if (tier < last)
            {
                ImGui.SameLine();
                if (ImGui.Button(Loc.Format(RelicsStrings.ArmorFinishSet, set.Tiers[last].Label) + "##armor_finish"))
                {
                    StartArmor(line, set, armorGroup!.Value, last);
                }
            }
        }

        if (armorGroup is null)
        {
            Widgets.TextWrapped(RelicsStrings.ArmorPickRole, MutedColor);
        }
        else if (stepRunner.IsRunning)
        {
            Widgets.TextWrapped(RelicsStrings.RunnerAnotherStepIsRunning, MutedColor);
        }
    }

    private void DrawArmorFarmGearset()
    {
        var progress = config.CurrentCharacterProgress();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(RelicsStrings.ArmorFarmAs);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Math.Min(190f * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().X));
        using (ImRaii.Disabled(stepRunner.IsRunning || CharacterScope.CurrentContentId == 0))
        using (var picker = ImRaii.Combo("##armor_farm_gearset", progress.ArmorFarmGearset < 0 ? RelicsStrings.ArmorCurrentGearset : progress.ArmorFarmGearsetName))
        {
            if (picker)
            {
                if (ImGui.Selectable(RelicsStrings.ArmorCurrentGearset, progress.ArmorFarmGearset < 0))
                {
                    progress.ArmorFarmGearset = -1;
                    config.OnSettingChanged();
                }

                foreach (var (job, id, itemLevel) in CombatGearsets().Where(set => JobLevel(set.Job) >= OccultLevel).OrderBy(set => set.Id))
                {
                    var name = GearsetName(id);
                    if (ImGui.Selectable($"{id + 1}. {name} ({GameText.Job(job)}, {itemLevel})##{id}", progress.ArmorFarmGearset == id))
                    {
                        progress.ArmorFarmGearset = id;
                        progress.ArmorFarmGearsetName = name;
                        config.OnSettingChanged();
                    }
                }
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(RelicsStrings.ArmorFarmAsTooltip);
        }
    }

    private void StartArmor(ArmorLine line, ArmorSet set, int role, int target)
    {
        InvalidateOwnershipCache();
        var run = new ArmorRun(set, line.Sets.Find(candidate => candidate.Name == ArmorCostCalculator.ArcanautsSet), role, target, [], []);
        var title = $"{GameText.Name(set.Name)} {set.Tiers[target].Label} ({ArmorRoleLabels[role]})";
        List<StepAction> actions = [];
        List<ManualStep> manual = [];
        FindStoredPieces(run, actions, manual);
        var pieces = ArmorPieces(run);
        string[] melded = [.. pieces.Select((piece, slot) => (piece, slot))
            .Where(entry => entry.piece.Blocked && !run.Stored.Contains(entry.slot))
            .Select(entry => ItemDisplayNames.Resolve(run.Piece(entry.slot, entry.piece.Level)))];
        if (melded.Length > 0)
        {
            manual.Add(Loc.Format(RelicsStrings.ArmorMelded, string.Join(", ", melded)));
        }

        if (!ArmorPlan.Complete(pieces, target))
        {
            if (!IsQuestDone(NorthHornQuest))
            {
                actions.Clear();
                manual.Add(Loc.Format(RelicsStrings.ArmorQuestFirst, QuestName(NorthHornQuest - 65536u)));
            }
            else if ((!BocchiIpc.IsReady ? "BOCCHI" : !KnightshopperIpc.IsReady ? "Knightshopper" : MissingForTalk()) is { } missing)
            {
                actions.Clear();
                manual.Add(NeedsPlugin(title, missing));
            }
            else if (PlanFarmGearset(actions, manual))
            {
                actions.Add(ArmorAction(run));
            }
        }

        chainLine = null;
        stepRunnerTitle = title;
        StartRun($"{line.LineName}|{target}|{role}", actions, manual);
    }

    private bool PlanFarmGearset(List<StepAction> actions, List<ManualStep> manual)
    {
        var progress = config.CurrentCharacterProgress();
        var gearset = progress.ArmorFarmGearset;
        var name = progress.ArmorFarmGearsetName;
        if (gearset < 0)
        {
            return true;
        }

        if (GearsetName(gearset) != name)
        {
            actions.Clear();
            manual.Add(Loc.Format(RelicsStrings.ArmorGearsetChanged, name));
            return false;
        }

        if (!IsInGearset(gearset))
        {
            actions.Add(SwitchGearsetAction(name, gearset, () => IsInGearset(gearset)));
        }

        return true;
    }

    // The way to a retainer leads out of the Horn, so stored pieces come first or are left to the player.
    private void FindStoredPieces(ArmorRun run, List<StepAction> fetch, List<ManualStep> manual)
    {
        var ownership = GetOwnership();
        List<uint> stored = [];
        for (var slot = 0; slot < ArmorSlots.Length; slot++)
        {
            var held = HeldTier(run, slot);
            var index = (run.Role * ArmorCostCalculator.PiecesPerSet) + slot;
            if (held < run.Target && run.Vision.Tiers.Skip(run.Target).Any(tier => ownership.IsArmorPieceOwned(tier.CollectType, index)))
            {
                run.Finished.Add(slot);
                continue;
            }

            for (var tier = run.Target - 1; tier > held; tier--)
            {
                if (MogVaultIpc.GetOwnedCount(run.Piece(slot, tier)) > 0)
                {
                    stored.Add(run.Piece(slot, tier));
                    break;
                }
            }
        }

        if (stored.Count == 0)
        {
            return;
        }

        uint[] atRetainers = Svc.ClientState.TerritoryType == NorthHorn || !MappingTheRealmIpc.IsReady
            ? []
            : [.. MogVaultIpc.Locations(CharacterScope.CurrentContentId, [.. stored]).Where(IsTakeable).Select(entry => entry.ItemId).Distinct()];
        if (atRetainers.Length > 0)
        {
            fetch.Add(RestockAction([.. atRetainers.Select(id => ItemDisplayNames.Resolve(id))],
                () => [.. atRetainers.Where(id => GetOnCharacterItemCount(id) == 0).Select(id => new Runner.Retainers.RetainerRequest(id, false, 1))]));
        }

        uint[] elsewhere = [.. stored.Except(atRetainers)];
        if (elsewhere.Length > 0)
        {
            run.Stored.UnionWith(Enumerable.Range(0, ArmorSlots.Length).Where(slot => run.Vision.Tiers.Select((_, tier) => run.Piece(slot, tier)).Any(elsewhere.Contains)));
            manual.Add(Loc.Format(RelicsStrings.RunnerOldRelicStored, string.Join(", ", elsewhere.Select(id => ItemDisplayNames.Resolve(id)))));
        }
    }

    private static int HeldTier(ArmorRun run, int slot)
    {
        var tier = run.Vision.Tiers.Count - 1;
        while (tier >= 0 && GetOnCharacterItemCount(run.Piece(slot, tier)) == 0)
        {
            tier--;
        }

        return tier;
    }

    private ArmorPiece[] ArmorPieces(ArmorRun run) =>
        [.. Enumerable.Range(0, ArmorSlots.Length).Select(slot =>
        {
            if (run.Finished.Contains(slot))
            {
                return new ArmorPiece(run.Target);
            }

            var level = HeldTier(run, slot);
            var blocked = run.Stored.Contains(slot) || (level >= 0 && level < run.Target && IsMelded(run.Piece(slot, level), slot));
            return new ArmorPiece(level, blocked, config.SwapArcanauts ? SwapTier(run, slot) : 0);
        })];

    private static int SwapTier(ArmorRun run, int slot)
    {
        for (var tier = Math.Min(run.Target, ArcanautSwapShops.Length - 1); tier > 0; tier--)
        {
            if (run.Arcanaut(slot, tier) is not 0 and var piece && GetOnCharacterItemCount(piece) > 0 && !IsMelded(piece, slot))
            {
                return tier;
            }
        }

        return 0;
    }

    private static unsafe bool IsMelded(uint piece, int slot)
    {
        var manager = InventoryManager.Instance();
        InventoryType[] containers = [InventoryType.EquippedItems, ArmorSlots[slot].Armoury, .. Bags];
        foreach (var type in containers)
        {
            var container = manager == null ? null : manager->GetInventoryContainer(type);
            for (var index = 0; container != null && index < container->Size; index++)
            {
                var item = container->GetInventorySlot(index);
                if (item != null && item->ItemId == piece && item->Materia[0] != 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static ArmorPurse ArmorPurseNow() =>
        new((int)GetOnCharacterItemCount(SilverObol), (int)GetOnCharacterItemCount(GoldObol), (int)GetOnCharacterItemCount(FinalFinalFixative));

    private StepAction ArmorAction(ArmorRun run)
    {
        bool Complete() => ArmorPlan.Complete(ArmorPieces(run), run.Target);
        int Worth() => ArmorPlan.Worth(ArmorPieces(run), ArmorPurseNow()) + (run.GoldRefused ? 1 : 0);
        return RunAction(
            RelicsStrings.RunnerArmor,
            () =>
            {
                var visits = new OccultVisits(Worth);
                return new ProgressLoop(() => Environment.TickCount64, Complete, Worth, () => (PlanArmorRound(run, visits), []));
            },
            Complete,
            loop => loop.Error ?? RelicsStrings.OccultNothingGained,
            loop => ArmorStatus(run, loop));
    }

    private string ArmorStatus(ArmorRun run, ProgressLoop loop)
    {
        var pieces = ArmorPieces(run);
        List<string> lines =
        [
            string.Join(" · ", new[] { SilverObol, GoldObol, FinalFinalFixative }.Select(item => $"{ItemDisplayNames.Resolve(item)} {GetOnCharacterItemCount(item):N0}")),
            .. Enumerable.Range(0, run.Target + 1).Select(tier =>
                $"{HeadingMark} {GameText.Name(run.Vision.Name)} {run.Vision.Tiers[tier].Label} {pieces.Count(piece => piece.Level >= tier)}/{pieces.Length}"),
        ];
        if (loop.CurrentLabel is { } now)
        {
            lines.Add($"{StatusSplit.Arrow} {now}");
        }

        if (loop.CurrentStatus is { } detail)
        {
            lines.Add(detail);
        }

        return string.Join("\n", lines);
    }

    private List<StepAction> PlanArmorRound(ArmorRun run, OccultVisits visits)
    {
        ArmorPurse Purse() => run.GoldRefused ? ArmorPurseNow() with { Gold = 0 } : ArmorPurseNow();
        bool Worthwhile() => ArmorPlan.WorthTheTrip(ArmorPieces(run), Purse(), run.Target);
        if (!Worthwhile())
        {
            return [NeedsBagSpace(NorthHornAction(Loc.Format(RelicsStrings.RunnerFarmOccult, ItemDisplayNames.Resolve(SilverObol)), Worthwhile, visits))];
        }

        List<StepAction> actions = [];
        if (Svc.ClientState.TerritoryType != NorthHorn)
        {
            actions.Add(NorthHornAction(Loc.Format(RelicsStrings.RunnerTravelTo, ZoneName(NorthHorn)), () => Svc.ClientState.TerritoryType == NorthHorn));
        }

        actions.Add(CampReturnAction());
        var purse = Purse();
        var moves = ArmorPlan.Moves(ArmorPieces(run), purse, run.Target);
        // The rest of the round counts on these fixatives, so it is planned again once they are bought or refused.
        if (moves.Find(move => move.Kind == ArmorMoveKind.BuyWithGold) is { Amount: > 0 } gold)
        {
            actions.Add(GoldPurchase(run, purse.Fixatives + gold.Amount));
            return actions;
        }

        (uint Item, uint Total)[] silver =
        [
            .. moves.Where(move => move.Kind == ArmorMoveKind.BuyPiece).Select(move => (run.Piece(move.Slot, 0), 1u)),
            .. moves.Where(move => move.Kind == ArmorMoveKind.BuyWithSilver).Select(move => (FinalFinalFixative, (uint)(purse.Fixatives + move.Amount))),
        ];
        if (silver.Length > 0)
        {
            actions.Add(KnightshopperAction(
                Loc.Format(RelicsStrings.RunnerBuy, string.Join(", ", silver.Select(entry => ItemDisplayNames.Resolve(entry.Item))), ItemDisplayNames.Resolve(SilverObol)),
                KnightshopperCurrency.OccultCrescent, () => silver, () => silver.All(entry => GetOnCharacterItemCount(entry.Item) >= entry.Total)));
        }

        ArmorMove[] trades = [.. moves.Where(move => move.Kind is ArmorMoveKind.Swap or ArmorMoveKind.Upgrade)];
        if (trades.Length > 0)
        {
            actions.Add(FindArmorerAction());
        }

        HashSet<int> worn = [];
        for (var index = 0; index < trades.Length; index++)
        {
            var (kind, slot, tier, _) = trades[index];
            var given = kind == ArmorMoveKind.Swap ? run.Arcanaut(slot, tier) : run.Piece(slot, tier - 1);
            var received = run.Piece(slot, tier);
            var (equipSlot, armoury) = ArmorSlots[slot];
            if (Equipped(equipSlot) == given)
            {
                worn.Add(slot);
                var takeOff = RetryAction(
                    Loc.Format(RelicsStrings.RunnerTakeOff, ItemDisplayNames.Resolve(given)),
                    () => Unequip(equipSlot, armoury),
                    () => Equipped(equipSlot) != given,
                    RelicsStrings.RunnerNoRoomInArmoury);
                actions.Add(takeOff with { Quiet = true });
            }

            actions.Add(ArmorerTrade(kind == ArmorMoveKind.Swap ? ArcanautSwapShops[tier] : PhantomUpgradeShops[tier], received));
            if (worn.Contains(slot) && !trades.Skip(index + 1).Any(later => later.Slot == slot))
            {
                var wear = EquipAction(received, armoury, equipSlot);
                actions.Add(wear with
                {
                    Quiet = true,
                    IsBusy = () =>
                    {
                        if (wear.IsBusy())
                        {
                            return true;
                        }

                        HashSet<int> upgraded = [.. worn.Select(piece => (int)ArmorSlots[piece].Slot)];
                        SaveUpgradedGearset(upgraded);
                        return false;
                    },
                });
            }
        }

        return actions;
    }

    private static unsafe void SaveUpgradedGearset(HashSet<int> upgraded)
    {
        var module = RaptureGearsetModule.Instance();
        var id = module == null ? -1 : module->CurrentGearsetIndex;
        if (id < 0 || !module->IsValidGearset(id))
        {
            return;
        }

        var gearset = module->GetGearset(id);
        if (!IsOnJob((Job)gearset->ClassJob))
        {
            return;
        }

        List<uint> saved = [];
        foreach (ref var item in gearset->Items)
        {
            saved.Add(item.ItemId % HighQualityOffset);
        }

        uint[] worn = [.. saved.Select((_, slot) => Equipped((ushort)slot))];
        if (ArmorPlan.OnlyUpgradesChanged(saved, worn, upgraded))
        {
            module->UpdateGearset(id);
        }
    }

    private StepAction NorthHornAction(string label, Func<bool> isDone, OccultVisits? visits = null)
    {
        var entries = catalog.Farming!.Occult.Values.Where(entry => entry.Territory == NorthHorn).ToList();
        return OccultRun(entries[0] with { Quest = 0 }, [.. entries.SelectMany(entry => entry.Fates).Distinct()],
            [.. entries.SelectMany(entry => entry.CriticalEncounters).Distinct()], label, isDone, visits);
    }

    private static string ShopName(uint shop) => Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.SpecialShop>().GetRowOrDefault(shop)?.Name.ToString() ?? string.Empty;

    // Knightshopper's IPC can't be told to pay with gold; when this fails the run goes on with silver.
    private static StepAction GoldPurchase(ArmorRun run, int goal)
    {
        int Missing() => goal - (int)GetOnCharacterItemCount(FinalFinalFixative);
        var name = ShopName(GoldFixativeShop);
        var world = new GameTradeWorld(NorthHornAntiquarian, NorthHorn, ArmorPlan.GoldPrice);
        var leaveUntil = 0L;
        var left = 0L;
        var purchase = RunAction(
            Loc.Format(RelicsStrings.RunnerBuy, ItemDisplayNames.Resolve(FinalFinalFixative), ItemDisplayNames.Resolve(GoldObol)),
            () => new TradeExchange(world, MappingTheRealmIpc.TripClock,
                entry => string.Equals(entry, name, StringComparison.OrdinalIgnoreCase), FinalFinalFixative, () => Missing() <= 0, Missing,
                question => ScriptMatch.HasNumber(question, Missing() * ArmorPlan.GoldPrice), GoldFixativeShop),
            () => run.GoldRefused || Missing() <= 0,
            trade => TradeFailureText(trade.Failure, trade.Detail));
        return purchase with
        {
            IsBusy = () =>
            {
                if (purchase.IsBusy())
                {
                    return true;
                }

                if (Missing() <= 0)
                {
                    return false;
                }

                var now = Environment.TickCount64;
                if (!run.GoldRefused)
                {
                    run.GoldRefused = true;
                    leaveUntil = now + LeaveShopMs;
                    RunnerLog($"Buying fixatives with gold failed, going on with silver: {purchase.WhyUnfinished?.Invoke()}");
                }

                if (now - left >= GearAttemptMs)
                {
                    left = now;
                    world.Leave();
                }

                return world.IsOpen && now < leaveUntil;
            },
        };
    }

    private static StepAction ArmorerTrade(uint shop, uint item)
    {
        bool Received() => GetOnCharacterItemCount(item) > 0;
        var name = ShopName(shop);
        return RunAction(
            Loc.Format(RelicsStrings.RunnerTradeFor, ItemDisplayNames.Resolve(item)),
            () => new TradeExchange(new GameTradeWorld(NorthHornArmorer, NorthHorn, atSight: true), MappingTheRealmIpc.TripClock,
                entry => string.Equals(entry, name, StringComparison.OrdinalIgnoreCase), item, Received, isHarmless: IsHarmlessTradeQuestion, menuHandler: shop),
            Received,
            run => TradeFailureText(run.Failure, run.Detail));
    }

    // The game's data has no position for the armorer; the antiquarian stands in the same camp.
    private static StepAction FindArmorerAction() => new(
        Loc.Format(RelicsStrings.RunnerTravelTo, NpcName(NorthHornArmorer)),
        () => MappingTheRealmIpc.TryTravelTo(NorthHorn, NorthHornAntiquarian, out var error) ? null : error,
        MappingTheRealmIpc.IsTravelling,
        () => Svc.Objects.Any(obj => obj.BaseId == NorthHornArmorer && obj.IsTargetable),
        MappingTheRealmIpc.StopOurs,
        null,
        () => MappingTheRealmIpc.RouteError() ?? RelicsStrings.TradeCouldntReachNpc,
        DrivesItself: true,
        Quiet: true);

    private static string NpcName(uint npc) => SheetText<Lumina.Excel.Sheets.ENpcResident>(npc, row => row.Singular);

    // After two minutes the walk to the shop starts from wherever the player is.
    private static StepAction CampReturnAction()
    {
        var giveUpAt = long.MaxValue;
        var tried = 0L;
        bool Arrived() => AtNorthHornCamp() || Environment.TickCount64 >= giveUpAt;
        return new(
            RelicsStrings.RunnerReturnToCamp,
            () =>
            {
                giveUpAt = Environment.TickCount64 + CampReturnMs;
                return null;
            },
            () =>
            {
                if (Arrived())
                {
                    return false;
                }

                if (Environment.TickCount64 - tried >= GearAttemptMs)
                {
                    tried = Environment.TickCount64;
                    TryReturnToCamp();
                }

                return true;
            },
            Arrived,
            () => { },
            DrivesItself: true,
            Quiet: true);
    }

    private static unsafe bool AtNorthHornCamp() => TerritoryInfo.Instance() is var info && info != null && info->SubAreaPlaceNameId == NorthHornCamp;

    private static unsafe void TryReturnToCamp()
    {
        if (Svc.Condition[ConditionFlag.InCombat] || Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.Casting])
        {
            return;
        }

        if (GenericHelpers.TryGetAddonMaster<AddonMaster.SelectYesno>("SelectYesno", out var dialog) && dialog.IsAddonReady)
        {
            if (Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Addon>().GetRowOrDefault(ReturnQuestion)?.Text is { } question && TextMatches(question, dialog.Text))
            {
                dialog.Yes();
            }

            return;
        }

        var actions = ActionManager.Instance();
        if (actions != null && actions->GetActionStatus(ActionType.GeneralAction, ReturnGeneralAction) == 0)
        {
            actions->UseAction(ActionType.GeneralAction, ReturnGeneralAction);
        }
    }
}
