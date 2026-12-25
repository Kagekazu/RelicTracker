using Dalamud.Game.ClientState.Conditions;
using ECommons;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using RelicTracker.IPC;
using Callback = ECommons.Automation.Callback;

namespace RelicTracker.Runner;

public sealed unsafe class GameGearWorld(Func<string, bool> isRepairQuestion) : IGearWorld
{
    private const uint RepairGeneralAction = 6;
    private const uint DismountGeneralAction = 23;
    private const int GearSlots = 13;
    private const uint RepairTalk = 720915; // CmnDefNpcRepair

    private static uint[] Menders => field ??= FindMenders();

    // The menders named in the script can be locked behind a quest (1008910).
    private static uint[] FindMenders()
    {
        var locked = Svc.Data.GetExcelSheet<CustomTalk>().GetRow(RepairTalk).Script
            .Where(line => line.ScriptInstruction.ExtractText().StartsWith("ENPC_", StringComparison.Ordinal))
            .Select(line => line.ScriptArg)
            .ToHashSet();
        return [.. Svc.Data.GetExcelSheet<ENpcBase>()
            .Where(npc => !locked.Contains(npc.RowId) && npc.ENpcData.Any(data => data.RowId == RepairTalk))
            .Select(npc => npc.RowId)];
    }

    public float LowestCondition
    {
        get
        {
            var manager = InventoryManager.Instance();
            var lowest = 100f;
            for (var slot = 0; manager != null && slot < GearSlots; slot++)
            {
                var item = manager->GetInventorySlot(InventoryType.EquippedItems, slot);
                if (item != null && item->ItemId != 0)
                {
                    lowest = Math.Min(lowest, item->Condition / 300f);
                }
            }

            return lowest;
        }
    }

    public bool InCombat => Svc.Condition[ConditionFlag.InCombat];

    public bool Busy => Svc.Condition[ConditionFlag.Occupied39] || Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Objects.LocalPlayer is null or { IsCasting: true };

    public bool InConversation => Svc.Condition[ConditionFlag.OccupiedInQuestEvent];

    public void RepairStep(bool atNpc)
    {
        if (Svc.Condition[ConditionFlag.Mounted])
        {
            ActionManager.Instance()->UseAction(ActionType.GeneralAction, DismountGeneralAction);
        }
        else if (Window() is var window && window == null)
        {
            if (!atNpc)
            {
                ActionManager.Instance()->UseAction(ActionType.GeneralAction, RepairGeneralAction);
            }
            else if (NearestMender() is { } npc)
            {
                var mender = new GameTradeWorld(npc.BaseId, Svc.ClientState.TerritoryType);
                if (mender.MenuRow(RepairTalk) is >= 0 and var row)
                {
                    mender.SelectListEntry(row);
                }
                else if (!InConversation)
                {
                    mender.Interact();
                }
            }
        }
        else if (GenericHelpers.TryGetAddonMaster<AddonMaster.SelectYesno>("SelectYesno", out var dialog) && dialog.IsAddonReady)
        {
            if (isRepairQuestion(dialog.Text))
            {
                dialog.Yes();
            }
        }
        else
        {
            new AddonMaster.Repair(window).RepairAll();
        }
    }

    public bool WindowOpen => Window() != null;

    public void CloseWindow()
    {
        var window = Window();
        if (window != null)
        {
            Callback.Fire(window, true, -1);
        }
    }

    public bool StartTrip() => MappingTheRealmIpc.TryTravelToNearestNpc(Menders, out _);

    public bool Travelling => MappingTheRealmIpc.IsTravelling();

    public bool TripFailed => MappingTheRealmIpc.RouteError() is not null;

    public void StopTrip() => MappingTheRealmIpc.StopOurs();

    private static Dalamud.Game.ClientState.Objects.Types.IGameObject? NearestMender() =>
        Svc.Objects.LocalPlayer is { } player
            ? Svc.Objects.Where(obj => Menders.Contains(obj.BaseId) && obj.IsTargetable)
                .MinBy(obj => System.Numerics.Vector3.Distance(obj.Position, player.Position))
            : null;

    private static AtkUnitBase* Window() =>
        GenericHelpers.TryGetAddonByName<AtkUnitBase>("Repair", out var window) && GenericHelpers.IsAddonReady(window) ? window : null;
}
