using Dalamud.Game.ClientState.Conditions;
using ECommons;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Callback = ECommons.Automation.Callback;

namespace RelicTracker.Runner.Scrolls;

// Window from IDA (AgentRelicSphere.ReceiveEvent 0x140CA8FE0, setup 0x140CA96F0): callback (0, entry) picks, 2 infuses, -1 closes.
public sealed unsafe class GameScrollWorld(Func<string, bool> isRiskQuestion, Func<uint, int> held) : IScrollWorld
{
    private const uint DismountGeneralAction = 23;
    private const int FirstEnabled = 115;
    private const int Entries = 28;

    public bool Busy => GenericHelpers.IsOccupied() || Svc.Condition[ConditionFlag.InCombat] || Svc.Objects.LocalPlayer is null or { IsCasting: true };

    public bool Mounted => Svc.Condition[ConditionFlag.Mounted];

    public void Dismount() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, DismountGeneralAction);

    public bool WindowOpen => Window() != null;

    public void OpenWindow(uint scroll) => AgentInventoryContext.Instance()->UseItem(scroll);

    // The window greys out materia of the wrong grade and stats that are full.
    public bool Select(int entry)
    {
        var window = Window();
        if (window == null || entry is < 0 or >= Entries || window->AtkValuesCount < FirstEnabled + Entries || window->AtkValues[FirstEnabled + entry].Int == 0)
        {
            return false;
        }

        Callback.Fire(window, true, 0, entry);
        return true;
    }

    public void Confirm() => Fire(2);

    public void CloseWindow() => Fire(-1);

    public string? QuestionText => Question()?.Text;

    public bool IsRiskQuestion(string question) => isRiskQuestion(question);

    public void AcceptRisk() => Question()?.Yes();

    public int Held(uint item) => held(item);

    private static void Fire(int value)
    {
        var window = Window();
        if (window != null)
        {
            Callback.Fire(window, true, value);
        }
    }

    private static AddonMaster.SelectYesno? Question() =>
        GenericHelpers.TryGetAddonMaster<AddonMaster.SelectYesno>("SelectYesno", out var dialog) && dialog.IsAddonReady ? dialog : null;

    private static AtkUnitBase* Window() =>
        GenericHelpers.TryGetAddonByName<AtkUnitBase>("RelicSphereScroll", out var window) && GenericHelpers.IsAddonReady(window) ? window : null;
}
