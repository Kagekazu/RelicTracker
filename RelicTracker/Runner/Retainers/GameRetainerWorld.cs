using Dalamud.Game.ClientState.Conditions;
using ECommons;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using RelicTracker.IPC;
using AtkValueType = FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType;
using Callback = ECommons.Automation.Callback;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace RelicTracker.Runner.Retainers;

// The retainer window steps come from Artisan (PunishXIV), Tasks/TaskSelectRetainer.cs.
public sealed unsafe class GameRetainerWorld : IRetainerWorld
{
    private const uint LastCrystal = 19;
    private const uint Dismount = 23;

    private static readonly uint[] Bells =
    [
        2000401, // Limsa Lominsa, Gridania, Ul'dah, Ishgard, the Firmament, the Gold Saucer, housing wards
        2000403, // Inn rooms
        2000441, // Mor Dhona, Idyllshire, Rhalgr's Reach, Kugane, Old Sharlayan, Radz-at-Han, Tuliyollal, Solution Nine, Cosmic zones
        2006565, // Doman Enclave, company workshops
        2010284, // The Crystarium, Eulmore
        2014985, // Sinus Ardorum
    ];

    private static readonly InventoryType[] Pages =
    [
        InventoryType.RetainerPage1, InventoryType.RetainerPage2, InventoryType.RetainerPage3, InventoryType.RetainerPage4,
        InventoryType.RetainerPage5, InventoryType.RetainerPage6, InventoryType.RetainerPage7, InventoryType.RetainerCrystals,
    ];

    private uint retrieveEntry;

    public string? StartTravel() => MappingTheRealmIpc.TryTravelToNearestObject(Bells, out var error) ? null : error;

    public bool Travelling => MappingTheRealmIpc.IsTravelling();

    public string? TravelError => MappingTheRealmIpc.RouteError();

    public void StopTravel() => MappingTheRealmIpc.StopOurs();

    public IReadOnlyList<RetainerStock> Stock { get; init; } = [];

    public uint InBags(uint item, bool hq)
    {
        var inventory = InventoryManager.Instance();
        return inventory == null ? 0 : (uint)Math.Max(0, inventory->GetInventoryItemCount(item, true) + (hq ? 0 : inventory->GetInventoryItemCount(item)));
    }

    public void Hold() => RetainerHelpersPause.Hold();

    public void Release() => RetainerHelpersPause.Release();

    public bool AtBell => Svc.Condition[ConditionFlag.OccupiedSummoningBell];

    public void Interact()
    {
        if (Svc.Condition[ConditionFlag.Mounted])
        {
            ActionManager.Instance()->UseAction(ActionType.GeneralAction, Dismount);
            return;
        }

        if (Svc.Objects.LocalPlayer is { } player && Svc.Objects.Where(obj => Bells.Contains(obj.BaseId) && obj.IsTargetable)
                .MinBy(obj => System.Numerics.Vector3.Distance(obj.Position, player.Position)) is { } bell)
        {
            Svc.Targets.Target = bell;
            TargetSystem.Instance()->InteractWithObject((GameObject*)bell.Address, false);
        }
    }

    public void SkipTalk()
    {
        if (AtBell && GenericHelpers.TryGetAddonMaster<AddonMaster.Talk>("Talk", out var talk) && talk.IsAddonReady && talk.Base->IsVisible)
        {
            talk.Click();
        }
    }

    public bool ListOpen => Ready("RetainerList", out _);

    public void SelectRetainer(ulong retainer)
    {
        if (!Ready("RetainerList", out var addon))
        {
            return;
        }

        for (var index = 0u; index < 10; index++)
        {
            var entry = RetainerManager.Instance()->GetRetainerBySortedIndex(index);
            if (entry == null || entry->RetainerId != retainer)
            {
                continue;
            }

            var name = entry->NameString;
            foreach (var row in new AddonMaster.RetainerList(addon).Retainers)
            {
                if (row.Name == name)
                {
                    row.Select();
                    return;
                }
            }
        }
    }

    public void CloseList()
    {
        if (Ready("RetainerList", out var addon))
        {
            Callback.Fire(addon, true, -1);
        }
    }

    public bool MenuOpen => MenuEntry(2383) is not null;

    public void ChooseItems() => MenuEntry(2378)?.Select();

    public void ChooseQuit() => MenuEntry(2383)?.Select();

    public bool InventoryOpen => Ready("InventoryRetainer", out _) || Ready("InventoryRetainerLarge", out _);

    public void CloseInventory()
    {
        var agent = AgentModule.Instance()->GetAgentByInternalId(AgentId.Retainer);
        if (agent->IsAgentActive())
        {
            agent->Hide();
        }
    }

    public uint Held(uint item, bool hq)
    {
        var total = 0u;
        foreach (var page in Pages)
        {
            var container = InventoryManager.Instance()->GetInventoryContainer(page);
            for (var index = 0; container != null && index < container->Size; index++)
            {
                var slot = container->GetInventorySlot(index);
                if (Matches(slot, item, hq))
                {
                    total += (uint)slot->Quantity;
                }
            }
        }

        return total;
    }

    // High quality first; the normal stacks follow once those are gone.
    public uint OpenStack(uint item, bool hq)
    {
        if (FindStack(item, true) is not { } found)
        {
            if (hq || FindStack(item, false) is not { } normal)
            {
                return 0;
            }

            found = normal;
        }

        var quantity = (uint)InventoryManager.Instance()->GetInventoryContainer(found.Page)->GetInventorySlot(found.Slot)->Quantity;
        retrieveEntry = quantity == 1 || item <= LastCrystal ? 98u : 773u;
        AgentInventoryContext.Instance()->OpenForItemSlot(found.Page, found.Slot, 0, AgentModule.Instance()->GetAgentByInternalId(AgentId.Retainer)->GetAddonId());
        return quantity;
    }

    public bool ItemMenuOpen => Ready("ContextMenu", out _);

    public void ChooseRetrieve()
    {
        var wanted = Text(retrieveEntry);
        var row = 0;
        foreach (var value in AgentInventoryContext.Instance()->EventParams)
        {
            if (value.Type != AtkValueType.String)
            {
                continue;
            }

            if (value.GetValueAsString() == wanted && Ready("ContextMenu", out var menu))
            {
                Callback.Fire(menu, true, 0, row, 0, 0, 0);
                return;
            }

            row++;
        }
    }

    public bool AmountOpen => Ready("InputNumeric", out _);

    public void EnterAmount(uint amount)
    {
        if (Ready("InputNumeric", out var addon))
        {
            Callback.Fire(addon, true, (int)amount);
        }
    }

    private static (InventoryType Page, int Slot)? FindStack(uint item, bool hq)
    {
        foreach (var page in Pages)
        {
            var container = InventoryManager.Instance()->GetInventoryContainer(page);
            for (var index = 0; container != null && index < container->Size; index++)
            {
                if (Matches(container->GetInventorySlot(index), item, hq))
                {
                    return (page, index);
                }
            }
        }

        return null;
    }

    private static bool Matches(InventoryItem* slot, uint item, bool hq) =>
        slot != null && slot->ItemId == item && (!hq || slot->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality));

    private static AddonMaster.SelectString.Entry? MenuEntry(uint addonRow)
    {
        if (!GenericHelpers.TryGetAddonByName<AddonSelectString>("SelectString", out var addon) || !GenericHelpers.IsAddonReady(&addon->AtkUnitBase))
        {
            return null;
        }

        var text = Text(addonRow);
        foreach (var entry in new AddonMaster.SelectString(addon).Entries)
        {
            if (entry.Text.StartsWith(text, StringComparison.Ordinal))
            {
                return entry;
            }
        }

        return null;
    }

    // The items entry ends with a live slot count, so only the fixed first part is compared.
    private static string Text(uint addonRow)
    {
        foreach (var payload in Svc.Data.GetExcelSheet<Addon>().GetRow(addonRow).Text)
        {
            if (payload.Type == Lumina.Text.ReadOnly.ReadOnlySePayloadType.Text)
            {
                return System.Text.Encoding.UTF8.GetString(payload.Body.Span);
            }
        }

        throw new InvalidOperationException($"Addon row {addonRow} has no text.");
    }

    private static bool Ready(string name, out AtkUnitBase* addon) =>
        GenericHelpers.TryGetAddonByName(name, out addon) && GenericHelpers.IsAddonReady(addon) && addon->IsVisible;
}
