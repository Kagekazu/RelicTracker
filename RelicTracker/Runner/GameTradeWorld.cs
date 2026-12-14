using ECommons;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using RelicTracker.IPC;
using Callback = ECommons.Automation.Callback;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace RelicTracker.Runner;

// AtkValue layout from IDA (AgentShop 0x140C9A930, AddonShopExchangeItem.OnRefresh 0x1412C4130, ReceiveEvent 0x1412C49F0).
public sealed unsafe class GameTradeWorld(uint npc, uint territory, bool skipTalk = false) : ITradeWorld
{
    private const int RowCount = 4;
    private const int ReceivedItems = 1066;
    private const int RowIndexes = 1310;
    private const int DialogReceivedItem = 8;

    public string? StartTravel() => MappingTheRealmIpc.TryTravelTo(territory, npc, out var error) ? null : error;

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

    public bool ShopOpen => Ready("ShopExchangeItem", out _);

    // The row comes from the open window by item, never from the sheet's order.
    public bool SelectRow(uint item, int amount)
    {
        if (!Ready("ShopExchangeItem", out var addon))
        {
            return false;
        }

        var rows = addon->AtkValues[RowCount].UInt;
        for (var row = 0; row < rows; row++)
        {
            if (BaseItem(addon->AtkValues[ReceivedItems + row].UInt) == item)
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

    // RelicSphereUpgrade (Novus and Zeta trades at Jalzahn): AtkValues[2] = the weapon handed in, [50] = ready,
    // callback 0 = confirm, anything else cancels the trade (IDA 0x141357CC0, 0x140CAB1E0).
    public string? UpgradeFrom => UpgradeWindow() is var window && window != null ? window->AtkValues[2].GetValueAsString() : null;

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

    public void SkipTalk() => Open<AddonMaster.Talk>("Talk")?.Click();

    public bool TakeHandIn() => TextAdvanceIpc.TryTakeHandIn(skipTalk);

    public void ReleaseHandIn() => TextAdvanceIpc.ReleaseHandIn();

    // Close(true) leaves the shop open and the player stuck in the conversation.
    public void CloseShop()
    {
        if (Ready("ShopExchangeItem", out var addon))
        {
            Callback.Fire(addon, true, -1);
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
