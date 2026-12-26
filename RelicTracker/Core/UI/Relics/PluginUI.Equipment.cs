using Dalamud.Interface.Utility;
using ECommons;
using ECommons.ExcelServices;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const long GearRetryMs = 10_000;
    private const long GearAttemptMs = 1_000;
    private const long GearBackMs = 60_000;
    private const int OccultLevel = 100;
    private const ushort MainHand = 0;
    private const ushort OffHand = 1;
    private const ushort SoulCrystal = 13;
    private const uint ShieldCategory = 11;
    private static readonly uint[] RepairQuestions =
    [
        861, // "Repair all displayed items for ... gil?"
        863, // "Repair as many of the displayed items as possible using the following materials?"
    ];
    private static readonly InventoryType[] Bags = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];

    // Addon 4384/4385/4388: a gearset whose weapon was upgraded away asks to equip a replacement.
    private static readonly uint[] MissingGearPrompts = [4384, 4385, 4388];

    private static bool IsOnJob(Job job) => PlayerJob.Current == job;

    private static unsafe List<(Job Job, int Id, int ItemLevel)> Gearsets()
    {
        List<(Job Job, int Id, int ItemLevel)> result = [];
        var module = RaptureGearsetModule.Instance();
        if (module == null)
        {
            return result;
        }

        foreach (ref var entry in module->Entries)
        {
            if (module->IsValidGearset(entry.Id) && entry.ClassJob != 0)
            {
                result.Add(((Job)entry.ClassJob, entry.Id, entry.ItemLevel));
            }
        }

        return result;
    }

    private static int GearsetFor(Job job) => Gearsets().Where(set => set.Job == job).Select(set => set.Id).FirstOrDefault(-1);

    private static unsafe string GearsetName(int gearset)
    {
        var module = RaptureGearsetModule.Instance();
        return module != null && module->IsValidGearset(gearset) ? module->GetGearset(gearset)->NameString : string.Empty;
    }

    private static unsafe bool IsInGearset(int gearset)
    {
        var module = RaptureGearsetModule.Instance();
        return module != null && module->CurrentGearsetIndex == gearset && module->IsValidGearset(gearset) && IsOnJob((Job)module->GetGearset(gearset)->ClassJob);
    }

    private static StepAction SwitchJobAction(Job job, int gearset) =>
        SwitchGearsetAction(Loc.Format(RelicsStrings.RunnerSwitchJob, GameText.Job(job)), () => gearset, () => IsOnJob(job));

    private void DrawFarmGearset(string tooltip)
    {
        var progress = config.CurrentCharacterProgress();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(RelicsStrings.ArmorFarmAs);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Math.Min(190f * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().X));
        using (ImRaii.Disabled(stepRunner.IsRunning || CharacterScope.CurrentContentId == 0))
        using (var picker = ImRaii.Combo("##farm_gearset", progress.ZoneFarmGearset < 0 ? RelicsStrings.ArmorCurrentGearset : progress.ZoneFarmGearsetName))
        {
            if (picker)
            {
                if (ImGui.Selectable(RelicsStrings.ArmorCurrentGearset, progress.ZoneFarmGearset < 0))
                {
                    progress.ZoneFarmGearset = -1;
                    config.OnSettingChanged();
                }

                DrawGearsetChoices(OccultLevel, progress.ZoneFarmGearset, (id, name) => (progress.ZoneFarmGearset, progress.ZoneFarmGearsetName) = (id, name));
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(tooltip);
        }
    }

    private void DrawGearsetChoices(int minLevel, int current, Action<int, string> choose)
    {
        foreach (var (job, id, itemLevel) in CombatGearsets().Where(set => JobLevel(set.Job) >= minLevel).OrderBy(set => set.Id))
        {
            var name = GearsetName(id);
            if (ImGui.Selectable($"{id + 1}. {name} ({GameText.Job(job)}, {itemLevel})##{id}", current == id))
            {
                choose(id, name);
                config.OnSettingChanged();
            }
        }
    }

    private bool AddFarmGearset(List<StepAction> actions, List<ManualStep> manual, out StepAction? back)
    {
        back = null;
        var progress = config.CurrentCharacterProgress();
        var gearset = progress.ZoneFarmGearset;
        var name = progress.ZoneFarmGearsetName;
        if (gearset < 0)
        {
            return true;
        }

        if (GearsetName(gearset) != name)
        {
            manual.Add(Loc.Format(RelicsStrings.ArmorGearsetChanged, name));
            return false;
        }

        var before = -1;
        var change = SwitchGearsetAction(Loc.Format(RelicsStrings.RunnerSwitchJob, name), () => gearset, () => IsInGearset(gearset));
        actions.Add(change with
        {
            Start = () =>
            {
                before = CurrentGearset();
                return change.Start();
            },
        });
        back = SwitchGearsetAction(RelicsStrings.RunnerGearBack, () => before, () => before < 0 || IsInGearset(before), GearBackMs) with { Quiet = true };
        return true;
    }

    private static unsafe int CurrentGearset()
    {
        var module = RaptureGearsetModule.Instance();
        return module != null && IsInGearset(module->CurrentGearsetIndex) ? module->CurrentGearsetIndex : -1;
    }

    private static StepAction SwitchGearsetAction(string label, Func<int> gearset, Func<bool> done, long giveUpMs = GearRetryMs)
    {
        var change = RetryAction(
            label,
            () => EquipGearset(gearset()),
            done,
            RelicsStrings.RunnerCouldntSwitchJob,
            giveUpMs);
        return change with { IsBusy = () => ConfirmMissingMainHand() || change.IsBusy() };
    }

    // The game refuses gear and job changes for a moment after crafting, a duty or a conversation.
    private static StepAction RetryAction(string label, Func<bool> attempt, Func<bool> done, string failure, long giveUpMs = GearRetryMs)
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
                if (done() || now - started > giveUpMs)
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

    private GearRepair Gear => field ??= new(
        new GameGearWorld(shown => RepairQuestions.Any(row => Svc.Data.GetExcelSheet<Addon>().GetRowOrDefault(row)?.Text is { } question && TextMatches(question, shown))),
        MappingTheRealmIpc.TripClock,
        () => config.RepairPercent);

    private void AddRepair(List<StepAction> actions) => actions.Add(new(
        RelicsStrings.RunnerRepair,
        () => null,
        Gear.Update,
        () => !Gear.Needed,
        Gear.Cancel,
        DrivesItself: true));

    private static unsafe bool EquipGearset(int gearset)
    {
        var module = RaptureGearsetModule.Instance();
        return module != null && module->EquipGearset(gearset) >= 0;
    }

    private static bool ConfirmMissingMainHand()
    {
        if (!GenericHelpers.TryGetAddonMaster<AddonMaster.SelectYesno>("SelectYesno", out var dialog) || !dialog.IsAddonReady)
        {
            return false;
        }

        var text = dialog.Text;
        var sheet = Svc.Data.GetExcelSheet<Addon>();
        if (MissingGearPrompts.Any(row => sheet.GetRowOrDefault(row)?.Text is { } prompt && TextMatches(prompt, text)))
        {
            dialog.Yes();
        }

        return true;
    }

    // Equipping another class's weapon would drop the job, so the gearset comes first.
    private static bool PlanJobAndWeapon(Job job, uint weapon, List<StepAction> actions, List<ManualStep> manual)
    {
        if (!IsOnJob(job))
        {
            if (GearsetFor(job) is not (var gearset and >= 0))
            {
                manual.Add(Loc.Format(RelicsStrings.RunnerNoGearsetFor, GameText.Job(job)));
                return false;
            }

            actions.Add(SwitchJobAction(job, gearset));
        }

        if (Equipped(MainHand) != weapon)
        {
            actions.Add(EquipRelicAction(weapon));
        }

        return true;
    }

    private static StepAction EquipRelicAction(uint weapon) => EquipAction(weapon, InventoryType.ArmoryMainHand, MainHand);

    private static StepAction EquipOffHandAction(uint shield) => EquipAction(shield, InventoryType.ArmoryOffHand, OffHand);

    private static void AddWear(uint weapon, Job job, List<StepAction> actions)
    {
        actions.Add(EquipRelicAction(weapon));
        if (job == Job.PLD)
        {
            var shield = GameText.Sheet<ItemUICategory>().GetRowOrDefault(ShieldCategory)?.Name.ExtractText() ?? string.Empty;
            actions.Add(RetryAction(
                Loc.Format(RelicsStrings.RunnerEquip, shield),
                () => Equip([InventoryType.ArmoryOffHand, .. Bags], OffHand, held => IsShieldOf(weapon, held)),
                () => IsShieldOf(weapon, Equipped(OffHand)),
                Loc.Format(RelicsStrings.RunnerRelicMissing, shield)));
        }
    }

    private static StepAction EquipAction(uint item, InventoryType armoury, ushort slot) => RetryAction(
        Loc.Format(RelicsStrings.RunnerEquip, ItemDisplayNames.Resolve(item)),
        () => Equip([armoury, .. Bags], slot, held => held == item),
        () => Equipped(slot) == item,
        Loc.Format(RelicsStrings.RunnerRelicMissing, ItemDisplayNames.Resolve(item)));

    // The game can't hand over equipped items, and a Paladin hands the shield over with the sword.
    private static void AddSwapOut(uint oldWeapon, Job job, List<StepAction> actions)
    {
        // Only the Armoury Chest: equipping a weapon from the bags would bind it.
        actions.Add(RetryAction(
            Loc.Format(RelicsStrings.RunnerSwapOutWeapon, ItemDisplayNames.Label([oldWeapon], string.Empty)),
            () => Equip([InventoryType.ArmoryMainHand], MainHand,
                held => held != 0 && held != oldWeapon && PlayerJob.ForItem(held).Contains(job)),
            () => Equipped(MainHand) != oldWeapon,
            Loc.Format(RelicsStrings.RunnerNoSpareWeapon, GameText.Job(job))) with
        {
            Quiet = true,
        });
        if (job == Job.PLD)
        {
            actions.Add(RetryAction(RelicsStrings.RunnerUnequipShield, UnequipOffHand, () => !IsShieldOf(oldWeapon, Equipped(OffHand)), RelicsStrings.RunnerNoRoomForShield) with { Quiet = true });
        }
    }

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

    private static bool UnequipOffHand() => Unequip(OffHand, InventoryType.ArmoryOffHand);

    private static unsafe bool Unequip(ushort slot, InventoryType type)
    {
        var manager = InventoryManager.Instance();
        var armoury = manager == null ? null : manager->GetInventoryContainer(type);
        for (ushort index = 0; armoury != null && index < armoury->Size; index++)
        {
            var item = armoury->GetInventorySlot(index);
            if (item != null && item->ItemId == 0)
            {
                return manager->MoveItemSlot(InventoryType.EquippedItems, slot, type, index, true) == 0;
            }
        }

        return false;
    }
}
