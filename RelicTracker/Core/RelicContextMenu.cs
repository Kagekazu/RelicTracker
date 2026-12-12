using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Game.Inventory;
using Dalamud.Game.Text.SeStringHandling;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using RelicTracker.Resources;
using RelicTracker.Resources.Shared;

namespace RelicTracker;

public enum RelicTrackerDestinationTab
{
    Relic,
    Tracker,
}

public sealed record RelicItemTarget(
    RelicTrackerDestinationTab Tab,
    string ExpansionId,
    string? CollectType = null,
    string? Job = null,
    string? Search = null,
    string? ArmorSet = null,
    int ArmorTier = -1,
    int ArmorPiece = -1)
{
    public string MenuLabel => Tab == RelicTrackerDestinationTab.Tracker
        ? Loc.Format(SharedStrings.OpenMaterialsX, CollectType is null ? GameText.Expansion(ExpansionId) : GameText.Name(CollectType))
        : Loc.Format(SharedStrings.OpenRelicX, GameText.Name(CollectType));
}

public sealed class RelicItemNavigationIndex
{
    private readonly Dictionary<uint, RelicItemTarget> byItemId = [];

    public RelicItemNavigationIndex(RelicDataService data, RelicCatalog catalog)
    {
        IndexMaterials(data, catalog);
        IndexArmorCurrency(data, catalog);
        IndexArmorPieces(catalog);
        IndexRelics(catalog);
        Svc.Log.Information("[RelicTracker] Indexed {Count} relic-related item IDs for context menu.", byItemId.Count);
    }

    public bool TryGet(GameInventoryItem item, out RelicItemTarget target)
    {
        target = null!;
        if (item.IsEmpty)
        {
            return false;
        }

        if (TryGet(item.BaseItemId, out target))
        {
            return true;
        }

        return item.ItemId != item.BaseItemId && TryGet(item.ItemId, out target);
    }

    private bool TryGet(uint itemId, out RelicItemTarget target) =>
        byItemId.TryGetValue(itemId, out target!);

    private void IndexMaterials(RelicDataService data, RelicCatalog catalog)
    {
        foreach ((string expansionId, ExpansionSheet sheet) in data.Expansions)
        {
            HashSet<uint> seen = [];
            foreach (ExpansionMaterialRow row in sheet.Materials)
            {
                if (row.MaterialIds.Count == 0)
                {
                    continue;
                }

                var material = row.Material?.Trim();
                var step = row.Step?.Trim();
                var target = new RelicItemTarget(
                    RelicTrackerDestinationTab.Tracker,
                    expansionId,
                    CollectType: catalog.LinesFor(expansionId).FirstOrDefault(line => line.Steps.Contains(step ?? string.Empty, StringComparer.OrdinalIgnoreCase))?.CollectType,
                    Search: material);
                foreach (uint itemId in row.MaterialIds)
                {
                    if (itemId > 0 && seen.Add(itemId))
                    {
                        Add(itemId, target);
                    }
                }
            }
        }
    }

    private void IndexArmorCurrency(RelicDataService data, RelicCatalog catalog)
    {
        foreach ((string expansionId, List<ArmorCostRow> costs) in data.ArmorCosts)
        {
            foreach (ArmorCostRow cost in costs)
            {
                Add(cost.CurrencyId, new RelicItemTarget(
                    RelicTrackerDestinationTab.Tracker,
                    expansionId,
                    CollectType: catalog.ArmorLinesFor(expansionId).FirstOrDefault()?.LineName,
                    Search: cost.Currency));
            }
        }
    }

    private void IndexArmorPieces(RelicCatalog catalog)
    {
        foreach (ArmorLine line in catalog.ArmorLines)
        {
            foreach (ArmorSet set in line.Sets)
            {
                for (int tierIndex = 0; tierIndex < set.Tiers.Count; tierIndex++)
                {
                    List<uint> pieceIds = set.Tiers[tierIndex].PieceIds;
                    for (int piece = 0; piece < pieceIds.Count; piece++)
                    {
                        Add(pieceIds[piece], new RelicItemTarget(
                            RelicTrackerDestinationTab.Relic,
                            line.Expansion,
                            CollectType: line.LineName,
                            ArmorSet: set.Name,
                            ArmorTier: tierIndex,
                            ArmorPiece: piece), preferRelic: true);
                    }
                }
            }
        }
    }

    private void IndexRelics(RelicCatalog catalog)
    {
        foreach (RelicLine line in catalog.Lines)
        {
            IReadOnlyList<string> jobs = line.JobList;
            for (int slot = 0; slot < line.Jobs; slot++)
            {
                string? job = slot < jobs.Count ? jobs[slot] : null;
                for (int tier = 0; tier < line.TierCount; tier++)
                {
                    uint relicId = line.RelicId(slot, tier);
                    if (relicId > 0)
                    {
                        AddRelic(relicId, line, job);
                    }

                    foreach (uint replicaId in line.RelicReplicas(slot, tier))
                    {
                        AddRelic(replicaId, line, job);
                    }
                }
            }
        }
    }

    private void AddRelic(uint itemId, RelicLine line, string? job)
    {
        Add(
            itemId,
            new RelicItemTarget(
                RelicTrackerDestinationTab.Relic,
                line.Expansion,
                CollectType: line.CollectType,
                Job: job),
            preferRelic: true);
    }

    private void Add(uint itemId, RelicItemTarget target, bool preferRelic = false)
    {
        if (itemId == 0)
        {
            return;
        }

        if (byItemId.TryGetValue(itemId, out RelicItemTarget? existing))
        {
            if (preferRelic && existing.Tab != RelicTrackerDestinationTab.Relic)
            {
                byItemId[itemId] = target;
            }

            return;
        }

        byItemId[itemId] = target;
    }
}

internal sealed unsafe class RelicContextMenu : IDisposable
{
    private readonly RelicItemNavigationIndex index;
    private readonly PluginUI ui;

    public RelicContextMenu(PluginUI ui, RelicItemNavigationIndex index)
    {
        this.ui = ui;
        this.index = index;
        Svc.ContextMenu.OnMenuOpened += OnMenuOpened;
    }

    public void Dispose() => Svc.ContextMenu.OnMenuOpened -= OnMenuOpened;

    private void OnMenuOpened(IMenuOpenedArgs args)
    {
        if (args.MenuType != ContextMenuType.Inventory)
        {
            return;
        }

        if (args.Target is not MenuTargetInventory inventory)
        {
            return;
        }

        if (!TryResolveInventoryItem(args, inventory, out GameInventoryItem item))
        {
            return;
        }

        if (!index.TryGet(item, out RelicItemTarget navigation))
        {
            return;
        }

        args.AddMenuItem(new MenuItem
        {
            Name = new SeStringBuilder().Append(navigation.MenuLabel).BuiltString,
            PrefixChar = 'R',
            PrefixColor = IMenuItem.DalamudDefaultPrefixColor,
            OnClicked = _ => ui.OpenTo(navigation),
        });
    }

    private static bool TryResolveInventoryItem(
        IMenuOpenedArgs args,
        MenuTargetInventory inventory,
        out GameInventoryItem item)
    {
        if (inventory.TargetItem is { IsEmpty: false } target)
        {
            item = target;
            return true;
        }

        AgentInventoryContext* agent = (AgentInventoryContext*)args.AgentPtr;
        return TryGetSlotItem(agent->TargetInventoryId, agent->TargetInventorySlotId, out item);
    }

    private static bool TryGetSlotItem(InventoryType inventoryType, int slot, out GameInventoryItem item)
    {
        item = default;
        if (slot < 0)
        {
            return false;
        }

        ReadOnlySpan<GameInventoryItem> items =
            Svc.GameInventory.GetInventoryItems((GameInventoryType)(uint)inventoryType);
        if (slot >= items.Length)
        {
            return false;
        }

        item = items[slot];
        return !item.IsEmpty;
    }
}
