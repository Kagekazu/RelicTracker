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
    private const ushort MainHand = 0;
    private const ushort OffHand = 1;
    private const ushort SoulCrystal = 13;
    private const float RepairedPercent = 99f;
    private const long RepairMs = 3 * 60_000;
    private const long RepairAgainMs = 30 * 60_000;
    private static long repairAgainAt;
    private static readonly InventoryType[] Bags = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];

    // A gearset whose weapon was upgraded away asks to equip a replacement (Addon 4384/4385/4388); only that prompt is answered.
    private static readonly uint[] MissingGearPrompts = [4384, 4385, 4388];

    private static bool IsOnJob(string? job) => string.Equals(EnglishJobs.Current, job, StringComparison.OrdinalIgnoreCase);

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

    private static int GearsetFor(string? job) => Gearsets().Where(set => set.Job == JobOf(job)).Select(set => set.Id).FirstOrDefault(-1);

    private static StepAction SwitchJobAction(string job, int gearset)
    {
        var change = RetryAction(
            Loc.Format(RelicsStrings.RunnerSwitchJob, GameText.Job(job)),
            () => EquipGearset(gearset),
            () => IsOnJob(job),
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

    private static unsafe float LowestGearCondition()
    {
        var manager = InventoryManager.Instance();
        var lowest = 100f;
        for (ushort slot = 0; manager != null && slot < SoulCrystal; slot++)
        {
            var item = manager->GetInventorySlot(InventoryType.EquippedItems, slot);
            if (item != null && item->ItemId != 0)
            {
                lowest = Math.Min(lowest, item->Condition / 300f);
            }
        }

        return lowest;
    }

    // A repair that can't be done (no dark matter, no gil) only costs its time once in a while; the duty runs anyway.
    private static void AddRepair(List<StepAction> actions)
    {
        if (Environment.TickCount64 < repairAgainAt || LowestGearCondition() is var lowest && lowest >= RepairedPercent
            || AutoDutyIpc.RepairPercent(CharacterScope.CurrentContentId) is not { } percent || lowest > percent
            || actions.Any(action => action.Label == RelicsStrings.RunnerRepair))
        {
            return;
        }

        var started = 0L;
        var gaveUp = false;
        static bool repaired() => LowestGearCondition() >= RepairedPercent;
        actions.Add(new(
            RelicsStrings.RunnerRepair,
            () =>
            {
                started = Environment.TickCount64;
                gaveUp = !AutoDutyIpc.Repair();
                return null;
            },
            () =>
            {
                if (gaveUp || repaired())
                {
                    return !gaveUp && GenericHelpers.IsOccupied();
                }

                if (Environment.TickCount64 - started < RepairMs)
                {
                    return true;
                }

                gaveUp = true;
                repairAgainAt = Environment.TickCount64 + RepairAgainMs;
                AutoDutyIpc.StopRepair();
                return false;
            },
            () => gaveUp || repaired(),
            AutoDutyIpc.StopRepair,
            DrivesItself: true));
    }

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
        var sheet = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Addon>();
        if (MissingGearPrompts.Any(row => sheet.GetRowOrDefault(row)?.Text is { } prompt && TextMatches(prompt, text)))
        {
            dialog.Yes();
        }

        return true;
    }

    // Equipping another class's weapon would drop the job, so the gearset comes first.
    private static bool PlanJobAndWeapon(string job, uint weapon, List<StepAction> actions, List<string> manual)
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

    private static StepAction EquipAction(uint item, InventoryType armoury, ushort slot) => RetryAction(
        Loc.Format(RelicsStrings.RunnerEquip, ItemDisplayNames.Resolve(item)),
        () => Equip([armoury, .. Bags], slot, held => held == item),
        () => Equipped(slot) == item,
        Loc.Format(RelicsStrings.RunnerRelicMissing, ItemDisplayNames.Resolve(item)));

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
}
