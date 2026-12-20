using Dalamud.Game.ClientState.Conditions;
using ECommons;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Callback = ECommons.Automation.Callback;

namespace RelicTracker.Runner.Crafting;

public sealed unsafe class GameDesynthWorld(Func<uint, int> held) : IDesynthWorld
{
    private const uint DismountGeneralAction = 23;
    private const int BulkCallback = 13;
    private const int BulkFlag = 0x441;
    private static readonly InventoryType[] Bags = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];

    public bool Busy => GenericHelpers.IsOccupied() || Svc.Condition[ConditionFlag.InCombat] || Svc.Objects.LocalPlayer is null or { IsCasting: true };

    public bool Mounted => Svc.Condition[ConditionFlag.Mounted];

    public void Dismount() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, DismountGeneralAction);

    public int Held(uint item) => held(item);

    public void Open(uint item)
    {
        foreach (var type in Bags)
        {
            var bag = InventoryManager.Instance()->GetInventoryContainer(type);
            for (var index = 0; bag != null && index < bag->Size; index++)
            {
                var slot = bag->GetInventorySlot(index);
                if (slot != null && slot->ItemId == item)
                {
                    AgentSalvage.Instance()->SalvageItem(slot);
                    return;
                }
            }
        }
    }

    public bool DialogOpen => Dialog() is not null;

    public void Confirm()
    {
        if (Dialog() is not { } dialog)
        {
            return;
        }

        // Left on, the game uses up the whole stack; the dialog's checkbox sends this (IDA 0x14130B3F0, 0x140CB35F0).
        Callback.Fire(dialog.Base, true, BulkCallback, false);
        if (*((byte*)AgentSalvage.Instance() + BulkFlag) == 0)
        {
            dialog.Desynthesize();
        }
    }

    public bool ResultOpen => Result() != null;

    public void CloseResult()
    {
        var result = Result();
        if (result != null)
        {
            result->Close(true);
        }
    }

    private static AddonMaster.SalvageDialog? Dialog() =>
        GenericHelpers.TryGetAddonMaster<AddonMaster.SalvageDialog>("SalvageDialog", out var dialog) && dialog.IsAddonReady ? dialog : null;

    private static AtkUnitBase* Result() =>
        GenericHelpers.TryGetAddonByName<AtkUnitBase>("SalvageResult", out var window) && GenericHelpers.IsAddonReady(window) ? window : null;
}
