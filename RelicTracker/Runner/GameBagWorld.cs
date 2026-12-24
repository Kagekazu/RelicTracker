using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons;
using ECommons.GameFunctions;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace RelicTracker.Runner;

public sealed unsafe class GameBagWorld(Func<uint, bool> isWanted) : IBagWorld
{
    private static readonly InventoryType[] Pages = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];

    private static readonly HashSet<uint> MaterialCategories =
    [
        45, // Ingredient
        48, // Stone
        49, // Metal
        50, // Lumber
        51, // Cloth
        52, // Leather
        53, // Bone
        54, // Reagent
    ];

    private static readonly HashSet<uint> DungeonTypes =
    [
        2, // Dungeons
        4, // Trials
        5, // Raids
    ];

    private ulong enemy;

    public bool Ready => Svc.Objects.LocalPlayer is not null && !Svc.Condition[ConditionFlag.BetweenAreas]
                         && Pages.All(page => Container(page) is var bag && bag != null && bag->IsLoaded);

    public bool InCombat => Svc.Condition[ConditionFlag.InCombat];

    public bool JustKilled()
    {
        if (Svc.Targets.Target is IBattleNpc { IsDead: false } target && target.IsHostile())
        {
            enemy = target.GameObjectId;
        }

        if (enemy == 0 || Svc.Objects.SearchById(enemy) is not { IsDead: true })
        {
            return false;
        }

        enemy = 0;
        return true;
    }

    public bool CanDiscard => !InCombat && !InDungeon && !GenericHelpers.IsOccupied() && Svc.Objects.LocalPlayer is { IsCasting: false, IsDead: false };

    public static int EmptySlots => (int)InventoryManager.Instance()->GetEmptySlotsInBag();

    public int FreeSlots => EmptySlots;

    public IReadOnlyList<BagItem> Items
    {
        get
        {
            List<BagItem> items = [];
            foreach (var page in Pages)
            {
                var bag = Container(page);
                for (var slot = 0; bag != null && slot < bag->Size; slot++)
                {
                    var item = bag->GetInventorySlot(slot);
                    if (item != null && item->ItemId != 0 && !item->IsSymbolic && !item->Flags.HasFlag(InventoryItem.ItemFlags.Collectable))
                    {
                        items.Add(new((uint)page, slot, item->ItemId, item->Quantity));
                    }
                }
            }

            return items;
        }
    }

    public bool IsJunk(uint item) =>
        Svc.Data.GetExcelSheet<Item>().GetRowOrDefault(item) is { IsUnique: false, IsUntradable: false, IsIndisposable: false } row
        && MaterialCategories.Contains(row.ItemUICategory.RowId) && !isWanted(item);

    public bool Discard(BagItem item)
    {
        var slot = InventoryManager.Instance()->GetInventorySlot((InventoryType)item.Page, item.Slot);
        if (slot == null || slot->ItemId != item.Item || slot->Quantity != item.Count)
        {
            return false;
        }

        var result = InventoryManager.Instance()->DiscardItem((InventoryType)item.Page, (ushort)item.Slot);
        Svc.Log.Information($"[Reliquary] Discarding {item.Count} x item {item.Item} from bag {item.Page}, slot {item.Slot}: {(result == 0 ? "sent" : $"refused ({result})")}");
        return result == 0;
    }

    private static InventoryContainer* Container(InventoryType page) =>
        InventoryManager.Instance() is var manager && manager != null ? manager->GetInventoryContainer(page) : null;

    private static bool InDungeon => GameMain.Instance() is var main && main != null
        && Svc.Data.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault(main->CurrentContentFinderConditionId) is { } content
        && DungeonTypes.Contains(content.ContentType.RowId);
}
