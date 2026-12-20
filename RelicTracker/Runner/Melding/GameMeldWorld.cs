using Dalamud.Game.ClientState.Conditions;
using ECommons;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using RelicTracker.Framework;
using Callback = ECommons.Automation.Callback;

namespace RelicTracker.Runner.Melding;

// AgentMateriaAttach: IDA 0x141049120, game 2026.11.25: callback (0, tab), (1, item row, ..), (2, materia row, open dialog, ..), -1 closes.
public sealed unsafe class GameMeldWorld(uint weapon, uint materia) : IMeldWorld
{
    private const uint DismountGeneralAction = 23;
    private const uint MeldingAction = 12;
    private const uint AdvancedMeldingAction = 13;
    public const uint MeldingUnlock = 11;
    private const uint AdvancedMeldingUnlock = 12;

    public bool Busy => GenericHelpers.IsOccupied() || Svc.Condition[ConditionFlag.InCombat] || Svc.Objects.LocalPlayer is null or { IsCasting: true };

    public bool Mounted => Svc.Condition[ConditionFlag.Mounted];

    public void Dismount() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, DismountGeneralAction);

    public bool WindowOpen => Window() != null;

    public bool Settled => WindowOpen && Agent->UpdateState == 0 && Agent->Data != null;

    public void Open() => ActionManager.Instance()->UseAction(ActionType.GeneralAction,
        UIState.Instance()->IsUnlockLinkUnlocked(AdvancedMeldingUnlock) ? AdvancedMeldingAction : MeldingAction);

    public void Close()
    {
        if (Window() != null)
        {
            Callback.Fire(Window(), true, -1);
        }
    }

    public bool OnRightTab => Tab is { } tab && Agent->Category == tab;

    public void PickTab()
    {
        if (Tab is { } tab)
        {
            Callback.Fire(Window(), true, 0, (int)tab);
        }
    }

    public bool WeaponPicked => Settled && Picked(Agent->Data->ItemArraySorted, Agent->SelectedItemIndex, Agent->ItemCount) is var item && item != null && IsWeapon(item);

    public bool PickWeapon() => Pick(1, Agent->Data->ItemArraySorted, Agent->ItemCount, item => IsWeapon((InventoryItem*)item));

    public bool MateriaPicked => Agent->Data != null && Picked(Agent->Data->MateriaArraySorted, Agent->SelectedMateriaIndex, Agent->MateriaCount) is var item && item != null && item->ItemId == materia;

    public bool PickMateria() => Pick(2, Agent->Data->MateriaArraySorted, Agent->MateriaCount, item => ((InventoryItem*)item)->ItemId == materia);

    public bool DialogOpen => Dialog() is not null;

    public int SuccessRate => Dialog()?.SuccessRate ?? 0;

    // The game refuses the meld before it has put the character in this state (IDA 0x1418F24F0).
    public bool ReadyToMeld => Svc.Condition[ConditionFlag.MeldingMateria];

    public void Confirm() => Dialog()?.Meld();

    public int Melded => ZodiacProgress.Melded(weapon, materia);

    private static AgentMateriaAttach* Agent => AgentMateriaAttach.Instance();

    private AgentMateriaAttach.FilterCategory? Tab
    {
        get
        {
            var item = ZodiacProgress.Find(weapon);
            return item == null ? null : item->Container switch
            {
                InventoryType.EquippedItems => AgentMateriaAttach.FilterCategory.Equipped,
                InventoryType.ArmoryMainHand or InventoryType.ArmoryOffHand => AgentMateriaAttach.FilterCategory.ArmouryWeapon,
                _ => AgentMateriaAttach.FilterCategory.Inventory,
            };
        }
    }

    // With two of the same weapon, the meld has to land on the one whose materia is counted.
    private bool IsWeapon(InventoryItem* item)
    {
        var wanted = ZodiacProgress.Find(weapon);
        return wanted != null && item->ItemId == weapon && item->Container == wanted->Container && item->Slot == wanted->Slot;
    }

    private static InventoryItem* Picked(AgentMateriaAttach.MateriaAttachEntry** rows, int row, int count) =>
        rows != null && row >= 0 && row < count && rows[row] != null ? rows[row]->Item : null;

    private static bool Pick(int callback, AgentMateriaAttach.MateriaAttachEntry** rows, int count, Func<nint, bool> wanted)
    {
        for (var row = 0; row < count; row++)
        {
            var item = Picked(rows, row, count);
            if (item != null && wanted((nint)item))
            {
                Callback.Fire(Window(), true, callback, row, 1, 0);
                return true;
            }
        }

        return false;
    }

    private static AddonMaster.MateriaAttachDialog? Dialog() =>
        GenericHelpers.TryGetAddonMaster<AddonMaster.MateriaAttachDialog>("MateriaAttachDialog", out var dialog) && dialog.IsAddonReady ? dialog : null;

    private static AtkUnitBase* Window() =>
        GenericHelpers.TryGetAddonByName<AtkUnitBase>("MateriaAttach", out var window) && GenericHelpers.IsAddonReady(window) ? window : null;
}
