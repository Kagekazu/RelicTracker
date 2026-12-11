using System.Numerics;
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
    private const float TalkRange = 6f;
    private const float ObjectTalkRange = 3.6f;

    // The game's check (0x140B8E050): flat distance minus both hitboxes, 6 y for NPCs, 3.6 y for objects; height -2 to +5.
    public bool NearNpc
    {
        get
        {
            if (Svc.ClientState.TerritoryType != territory || Npc() is not { } target || Svc.Objects.LocalPlayer is not { } player)
            {
                return false;
            }

            var flat = Vector2.Distance(new(player.Position.X, player.Position.Z), new(target.Position.X, target.Position.Z))
                       - player.HitboxRadius - target.HitboxRadius;
            var height = target.Position.Y - player.Position.Y;
            var limit = target.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventObj ? ObjectTalkRange : TalkRange;
            return flat <= limit && height is >= -2f and <= 5f;
        }
    }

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

    public string? QuestionText =>
        GenericHelpers.TryGetAddonByName<AddonSelectYesno>("SelectYesno", out var addon) && GenericHelpers.IsAddonReady(&addon->AtkUnitBase)
            ? new AddonMaster.SelectYesno(addon).Text
            : null;

    public IReadOnlyList<string>? ListEntries
    {
        get
        {
            if (GenericHelpers.TryGetAddonByName<AddonSelectString>("SelectString", out var select) && GenericHelpers.IsAddonReady(&select->AtkUnitBase))
            {
                return [.. new AddonMaster.SelectString(select).Entries.Select(entry => entry.Text)];
            }

            if (GenericHelpers.TryGetAddonByName<AddonSelectIconString>("SelectIconString", out var icons) && GenericHelpers.IsAddonReady(&icons->AtkUnitBase))
            {
                return [.. new AddonMaster.SelectIconString(icons).Entries.Select(entry => entry.Text)];
            }

            return null;
        }
    }

    public bool SelectListEntry(int index)
    {
        if (GenericHelpers.TryGetAddonByName<AddonSelectString>("SelectString", out var select) && GenericHelpers.IsAddonReady(&select->AtkUnitBase))
        {
            var entries = new AddonMaster.SelectString(select).Entries;
            if (index < entries.Length)
            {
                entries[index].Select();
                return true;
            }
        }
        else if (GenericHelpers.TryGetAddonByName<AddonSelectIconString>("SelectIconString", out var icons) && GenericHelpers.IsAddonReady(&icons->AtkUnitBase))
        {
            var entries = new AddonMaster.SelectIconString(icons).Entries;
            if (index < entries.Length)
            {
                entries[index].Select();
                return true;
            }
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
        if (GenericHelpers.TryGetAddonByName<AddonSelectYesno>("SelectYesno", out var addon) && GenericHelpers.IsAddonReady(&addon->AtkUnitBase))
        {
            var dialog = new AddonMaster.SelectYesno(addon);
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

    public bool TakeHandIn() => TextAdvanceIpc.TryTakeHandIn(skipTalk);

    public void ReleaseHandIn() => TextAdvanceIpc.ReleaseHandIn();

    public void CloseShop()
    {
        if (Ready("ShopExchangeItem", out var addon))
        {
            addon->Close(true);
        }
    }

    private Dalamud.Game.ClientState.Objects.Types.IGameObject? Npc() =>
        Svc.Objects.FirstOrDefault(obj => obj.BaseId == npc && obj.IsTargetable);

    private static bool Ready(string name, out AtkUnitBase* addon) =>
        GenericHelpers.TryGetAddonByName(name, out addon) && GenericHelpers.IsAddonReady(addon) && addon->IsVisible;

    // Shop windows add 1,000,000 for HQ and 500,000 for collectables.
    private static uint BaseItem(uint id) => id % 500_000;
}
