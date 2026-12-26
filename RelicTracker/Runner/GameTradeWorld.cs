using Dalamud.Game.ClientState.Conditions;
using ECommons;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using RelicTracker.IPC;
using Callback = ECommons.Automation.Callback;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace RelicTracker.Runner;

// AtkValue layout: IDA 0x140C9A930, 0x1412C4130, 0x1412C49F0.
public sealed unsafe class GameTradeWorld(uint npc, uint territory, uint price = 0, bool atSight = false) : ITradeWorld
{
    private const int RowCount = 4;
    private const int Prices = 456;
    private const int ReceivedItems = 1066;
    private const int RowIndexes = 1310;
    private const int DialogReceivedItem = 8;

    public string? StartTravel() =>
        atSight && Npc() is { } seen
            ? MappingTheRealmIpc.TryTravelToObject(territory, seen.Position, npc, 0f, out var error) ? null : error
            : MappingTheRealmIpc.TryTravelTo(territory, npc, out error) ? null : error;

    public bool Travelling => MappingTheRealmIpc.IsTravelling();

    public string? TravelError => MappingTheRealmIpc.RouteError();

    public void StopTravel() => MappingTheRealmIpc.StopOurs();

    public bool Interact()
    {
        if (Npc() is not { } target)
        {
            return false;
        }

        Svc.Targets.Target = target;
        // Its return value means nothing for NPCs and objects; the window opening is the real answer.
        TargetSystem.Instance()->InteractWithObject((GameObject*)target.Address, false);
        return true;
    }

    public bool ShopOpen => Shop(out _);

    private bool Shop(out AtkUnitBase* addon) => Ready("ShopExchangeItem", out addon) || (price != 0 && Ready("ShopExchangeCurrency", out addon));

    // The row comes from the open window by item, never from the sheet's order.
    public bool SelectRow(uint item, int amount)
    {
        if (!Shop(out var addon))
        {
            return false;
        }

        var rows = addon->AtkValues[RowCount].UInt;
        for (var row = 0; row < rows; row++)
        {
            if (BaseItem(addon->AtkValues[ReceivedItems + row].UInt) == item && (price == 0 || addon->AtkValues[Prices + row].UInt == price))
            {
                Callback.Fire(addon, true, 0, (int)addon->AtkValues[RowIndexes + row].UInt, amount);
                return true;
            }
        }

        return false;
    }

    public uint? DialogItem =>
        Ready("ShopExchangeItemDialog", out var addon) ? BaseItem(addon->AtkValues[DialogReceivedItem].UInt) : null;

    public void ConfirmDialog()
    {
        if (Ready("ShopExchangeItemDialog", out var addon))
        {
            new AddonMaster.ShopExchangeItemDialog(addon).Exchange();
        }
    }

    public void CancelDialog()
    {
        if (Ready("ShopExchangeItemDialog", out var addon))
        {
            new AddonMaster.ShopExchangeItemDialog(addon).Cancel();
        }
    }

    public string? QuestionText => Open<AddonMaster.SelectYesno>("SelectYesno")?.Text;

    public IReadOnlyList<string>? ListEntries =>
        Open<AddonMaster.SelectString>("SelectString") is { } select ? [.. select.Entries.Select(entry => entry.Text)]
        : Open<AddonMaster.SelectIconString>("SelectIconString") is { } icons ? [.. icons.Entries.Select(entry => entry.Text)]
        : null;

    // Rows match the selector's options (IDA 0x140B8C3A0); a menu built by a script has none.
    public int MenuRow(uint handler)
    {
        var selector = EventHandlerSelector.Instance();
        if (selector == null || selector->Target == null || !Ready("SelectIconString", out var list) || list->Id != selector->AddonId)
        {
            return -1;
        }

        for (var row = 0; row < selector->OptionsCount; row++)
        {
            if (selector->Options[row].Handler is var option && option != null && option->Info.EventId.Id == handler)
            {
                Svc.Log.Information($"[Reliquary] NPC menu: {handler} is row {row}");
                return row;
            }
        }

        Svc.Log.Information($"[Reliquary] NPC menu: {handler} is none of the {selector->OptionsCount} options, going by the text");
        return -1;
    }

    public bool SelectListEntry(int index)
    {
        if (Open<AddonMaster.SelectString>("SelectString") is { } select && index < select.Entries.Length)
        {
            select.Entries[index].Select();
            return true;
        }

        if (Open<AddonMaster.SelectIconString>("SelectIconString") is { } icons && index < icons.Entries.Length)
        {
            icons.Entries[index].Select();
            return true;
        }

        return false;
    }

    // IDA 0x140C379B0, 0x140CAB1E0: the weapon handed in is the item ID at +8 ([2] is a title); [50] = ready, callback 0 = confirm.
    public uint UpgradeFrom => UpgradeWindow() != null ? *(uint*)((byte*)&UIState.Instance()->RelicSphereUpgrade + 8) : 0;

    public void ConfirmUpgrade()
    {
        if (UpgradeWindow() is var window && window != null)
        {
            Callback.Fire(window, true, 0);
        }
    }

    private static AtkUnitBase* UpgradeWindow() =>
        GenericHelpers.TryGetAddonByName<AtkUnitBase>("RelicSphereUpgrade", out var window) && GenericHelpers.IsAddonReady(window)
        && window->AtkValuesCount > 50 && window->AtkValues[50].Int != 0 ? window : null;

    public void AnswerYesNo(bool yes)
    {
        if (Open<AddonMaster.SelectYesno>("SelectYesno") is { } dialog)
        {
            if (yes)
            {
                dialog.Yes();
            }
            else
            {
                dialog.No();
            }
        }
    }

    public bool Talking => Ready("Talk", out _);

    public bool InCutscene => Svc.Condition[ConditionFlag.OccupiedInCutSceneEvent] || Svc.Condition[ConditionFlag.WatchingCutscene] || Svc.Condition[ConditionFlag.WatchingCutscene78];

    public void SkipTalk() => Open<AddonMaster.Talk>("Talk")?.Click();

    public bool RequestOpen => IsRequestOpen;

    public static bool IsRequestOpen => AgentNpcTrade.Instance()->IsAgentActive() && Ready("Request", out _);

    public uint FillRequest() => FillOpenRequest();

    // Filling through the agent follows ffxiv_satisfy (AgentNpcTradeExtensions).
    // IDA 0x140FB7F90 (AgentNpcTrade.ReceiveEvent): kind 0 [2, slot] lists the slot's items, kind 1 [0, choice] moves one into InventoryType.HandIn.
    public static uint FillOpenRequest()
    {
        var agent = AgentNpcTrade.Instance();
        var handIn = InventoryManager.Instance()->GetInventoryContainer(InventoryType.HandIn);
        if (!IsRequestOpen || handIn == null || (agent->SelectedTurnInSlot >= 0 && agent->SelectedTurnInSlotItemOptions > 0))
        {
            return 0;
        }

        ref var requests = ref UIState.Instance()->NpcTrade.Requests;
        for (var slot = 0; slot < requests.Count; slot++)
        {
            if (handIn->GetInventorySlot(slot)->ItemId != 0)
            {
                continue;
            }

            SendTrade(agent, 0, 2, slot);
            var offered = agent->SelectedTurnInSlotItemOptions > 0;
            // Also with nothing offered: only this event sets the picked slot back, and a picked slot blocks every later fill.
            SendTrade(agent, 1, 0, 0);
            return offered ? 0 : requests.Items[slot].ItemId;
        }

        if (Ready("Request", out var window) && ((AddonRequest*)window)->HandOverButton is var button && button != null && button->IsEnabled)
        {
            new AddonMaster.Request(window).HandOver();
        }

        return 0;
    }

    private static void SendTrade(AgentNpcTrade* agent, ulong kind, int action, int value)
    {
        var result = new AtkValue();
        var values = stackalloc AtkValue[4];
        values[0].SetInt(action);
        values[1].SetInt(value);
        values[2].SetInt(0);
        values[3].SetInt(0);
        agent->ReceiveEvent(&result, values, 4, kind);
    }

    // Close(true) leaves the shop open and the player stuck in the conversation.
    public void CloseShop()
    {
        if (Shop(out var addon))
        {
            Callback.Fire(addon, true, -1);
        }
    }

    public bool IsOpen => ShopOpen || QuestionText is not null || ListEntries is not null;

    public void Leave()
    {
        if (QuestionText is not null)
        {
            AnswerYesNo(false);
        }
        else if (ShopOpen)
        {
            CloseShop();
        }
        else if (Ready("SelectIconString", out var list) || Ready("SelectString", out list))
        {
            Callback.Fire(list, true, -1);
        }
    }

    private Dalamud.Game.ClientState.Objects.Types.IGameObject? Npc() =>
        Svc.Objects.FirstOrDefault(obj => obj.BaseId == npc && obj.IsTargetable);

    private static T? Open<T>(string name) where T : class, IAddonMasterBase =>
        GenericHelpers.TryGetAddonMaster<T>(name, out var window) && window.IsAddonReady ? window : null;

    private static bool Ready(string name, out AtkUnitBase* addon) =>
        GenericHelpers.TryGetAddonByName(name, out addon) && GenericHelpers.IsAddonReady(addon);

    // Shop windows add 1,000,000 for HQ and 500,000 for collectables.
    private static uint BaseItem(uint id) => id % 500_000;
}
