using Dalamud.Game.ClientState.Conditions;
using ECommons;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Callback = ECommons.Automation.Callback;

namespace RelicTracker.Runner;

public sealed unsafe class GameGearWorld(Func<string, bool> isRepairQuestion) : IGearWorld
{
    private const uint RepairGeneralAction = 6;
    private const uint DismountGeneralAction = 23;
    private const int GearSlots = 13;

    // Each opens the repair window when talked to; by Grand Company, Ul'dah's for players without one.
    private static (uint Npc, uint Territory) Mender => PlayerState.Instance()->GrandCompany switch
    {
        1 => (1003251, 128), // Leofrun, Limsa Lominsa Upper Decks
        2 => (1000394, 132), // Erkenbaud, New Gridania
        _ => (1004416, 130), // Zuzutyro, Steps of Nald
    };

    private GameTradeWorld? trip;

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
            else if (!InConversation)
            {
                trip?.Interact();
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

    public bool StartTrip()
    {
        var (npc, territory) = Mender;
        trip = new(npc, territory);
        return trip.StartTravel() is null;
    }

    public bool Travelling => trip?.Travelling == true;

    public void StopTrip()
    {
        if (Travelling)
        {
            trip?.StopTravel();
        }
    }

    private static AtkUnitBase* Window() =>
        GenericHelpers.TryGetAddonByName<AtkUnitBase>("Repair", out var window) && GenericHelpers.IsAddonReady(window) ? window : null;
}
