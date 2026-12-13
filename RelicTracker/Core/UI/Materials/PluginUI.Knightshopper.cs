using RelicTracker.IPC;
using FFXIVClientStructs.FFXIV.Client.Game;
using RelicTracker.Resources;
using RelicTracker.Resources.Materials;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const long KnightshopperStatusPollMs = 250;

    private KnightshopperStatus? knightshopperStatus;
    private long knightshopperStatusTick;
    private bool knightshopperSawRunning;
    private StatusMessage? knightshopperResult;
    private Task<(bool Saved, string Message)>? knightshopperSync;

    private readonly record struct KnightshopperPurchase(uint ItemId, string Name, uint Short);

    // True while a purchase is running, so callers can hide their buy buttons.
    private void DrawKnightshopperSaveAllButton(
        Dictionary<KnightshopperCurrency, List<KnightshopperPurchase>> groups, string scope, string? listPurpose)
    {
        var name = listPurpose is null ? $"Reliquary materials - {scope}" : $"Reliquary materials - {scope} - {listPurpose}";
        using (ImRaii.Disabled(knightshopperSync is not null))
        {
            if (ImGui.SmallButton(MaterialsStrings.SaveShoppingList + "##ks_save_all"))
            {
                ulong character = CharacterScope.CurrentContentId;
                var lists = groups.Select(pair => (pair.Key, WithStorage(KnightshopperTargets(pair.Value)))).ToArray();
                knightshopperSync = Svc.Framework.RunOnFrameworkThread(() =>
                {
                    if (character == 0 || character != CharacterScope.CurrentContentId)
                    {
                        return (false, MaterialsStrings.CharacterChangedReopenPageAndSaveList);
                    }

                    (bool Saved, string Message) result = (false, string.Empty);
                    foreach (var (currency, targets) in lists)
                    {
                        result = KnightshopperIpc.SyncList(currency, name, targets);
                        if (!result.Saved)
                        {
                            break;
                        }
                    }

                    return result;
                });
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(
                string.Join("\n", groups.Keys.Select(currency => Loc.Format(MaterialsStrings.FindListInKnightshopperUnderCurrency, name, KnightshopperIpc.CurrencyLabel(currency))))
                + "\n" + MaterialsStrings.SavingAgainReplacesListNothingPurchased + "\n\n"
                + string.Join("\n", groups.Values.SelectMany(items => items).Select(item => $"  {item.Short:N0} × {item.Name}")));
        }
    }

    private bool DrawKnightshopperStatus()
    {
        if (knightshopperSync is { IsCompleted: true } sync)
        {
            knightshopperSync = null;
            if (sync.IsCompletedSuccessfully)
            {
                var result = sync.Result;
                knightshopperResult = new(result.Message, !result.Saved);
            }
            else
            {
                knightshopperResult = new(MaterialsStrings.SavingWasInterruptedTryAgain, true);
            }
        }

        if (KnightshopperIpc.IsReady && DrawKnightshopperProgress())
        {
            return true;
        }

        DrawStatusMessage(ref knightshopperResult, "ks_dismiss");
        return false;
    }

    private void DrawKnightshopperSaveButton(
        KnightshopperCurrency currency, IReadOnlyList<KnightshopperPurchase> items, string scope, string? listPurpose = null,
        string? label = null)
    {
        var name = $"Reliquary materials - {scope}";
        if (listPurpose is not null)
        {
            name = $"{name} - {listPurpose}";
        }
        using (ImRaii.Disabled(knightshopperSync is not null))
        {
            if (ImGui.SmallButton($"{label ?? MaterialsStrings.SaveShoppingList}##ks_save_{currency}"))
            {
                ulong character = CharacterScope.CurrentContentId;
                var itemsToSave = items.ToArray();
                knightshopperSync = Svc.Framework.RunOnFrameworkThread(() =>
                    character == 0 || character != CharacterScope.CurrentContentId
                        ? (false, MaterialsStrings.CharacterChangedReopenPageAndSaveList)
                        : KnightshopperIpc.SyncList(currency, name, WithStorage(KnightshopperTargets(itemsToSave))));
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(
                Loc.Format(MaterialsStrings.FindListInKnightshopperUnderCurrency, name, KnightshopperIpc.CurrencyLabel(currency)) + "\n"
                + MaterialsStrings.SavingAgainReplacesListNothingPurchased + "\n\n"
                + string.Join("\n", items.Select(item => $"  {item.Short:N0} × {item.Name}")));
        }
    }

    // Each action tracks its own purchase: the Materials tab clears the shared one when it sees it finish.
    private static StepAction KnightshopperAction(string label, KnightshopperCurrency currency, Func<(uint ItemId, uint Quantity)[]> targets, Func<bool> isDone)
    {
        Guid? operation = null;
        KnightshopperStatus? last = null;
        return new(
            label,
            () =>
            {
                var started = KnightshopperIpc.TryStartItems(currency, WithStorage(targets()), out var id, out var message);
                operation = started ? id : null;
                last = null;
                return started ? null : message;
            },
            () => operation is { } id
                && (last = KnightshopperIpc.GetStatus(id) ?? (KnightshopperIpc.IsReady ? last : null)) is { State: KnightshopperPurchaseState.Running or KnightshopperPurchaseState.CancellationRequested },
            isDone,
            () =>
            {
                if (operation is { } id)
                {
                    KnightshopperIpc.Cancel(id);
                }
            },
            null,
            () => last is { State: KnightshopperPurchaseState.Failed, Message.Length: > 0 } failed ? Loc.Format(MaterialsStrings.KnightshopperFailed, failed.Message) : null);
    }

    private bool DrawKnightshopperProgress()
    {
        if (KnightshopperIpc.ActiveOperation is null)
        {
            return false;
        }

        long now = Environment.TickCount64;
        if (knightshopperStatus is null || now - knightshopperStatusTick >= KnightshopperStatusPollMs)
        {
            // One failed poll keeps the last status, so a running purchase keeps its progress and Cancel.
            knightshopperStatus = KnightshopperIpc.GetActiveStatus() ?? (KnightshopperIpc.IsReady ? knightshopperStatus : null);
            knightshopperStatusTick = now;
        }

        if (knightshopperStatus is not { } status || status.State == KnightshopperPurchaseState.Unknown || status.IsFinished)
        {
            if (knightshopperSawRunning && knightshopperStatus is { IsFinished: true } finished)
            {
                knightshopperResult = new(
                    finished.State switch
                    {
                        KnightshopperPurchaseState.Succeeded => MaterialsStrings.KnightshopperFinishedBuying,
                        KnightshopperPurchaseState.Cancelled => MaterialsStrings.KnightshopperRunCancelled,
                        _ => string.IsNullOrWhiteSpace(finished.Message)
                            ? MaterialsStrings.KnightshopperStoppedBeforeFinishing
                            : Loc.Format(MaterialsStrings.KnightshopperFailed, finished.Message),
                    },
                    finished.State != KnightshopperPurchaseState.Succeeded);
            }

            KnightshopperIpc.ClearActive();
            knightshopperStatus = null;
            knightshopperSawRunning = false;
            return false;
        }

        knightshopperSawRunning = true;

        var currencyLabel = KnightshopperIpc.ActiveCurrency is { } currency ? KnightshopperIpc.CurrencyLabel(currency) : MaterialsStrings.Items;
        var item = status.CurrentItemId != 0 ? ItemDisplayNames.Label([status.CurrentItemId], string.Empty) : string.Empty;
        ImGui.TextColored(
            WarningColor,
            Loc.Format(MaterialsStrings.KnightshopperBuyingWithCurrency, currencyLabel, Math.Min(status.CurrentIndex + 1, status.TotalItems), status.TotalItems, item).TrimEnd());
        ImGui.SameLine();
        using (ImRaii.Disabled(status.State == KnightshopperPurchaseState.CancellationRequested))
        {
            if (ImGui.SmallButton(MaterialsStrings.Cancel + "##ks_cancel"))
            {
                KnightshopperIpc.CancelActive();
            }
        }

        if (!string.IsNullOrWhiteSpace(status.Message))
        {
            ImGui.TextColored(MutedColor, status.Message);
        }

        return true;
    }

    private Dictionary<KnightshopperCurrency, List<KnightshopperPurchase>> GroupKnightshopperPurchases(
        IReadOnlyList<ShoppingMaterialRow> materials)
    {
        Dictionary<KnightshopperCurrency, List<KnightshopperPurchase>> groups = [];
        foreach (var row in materials)
        {
            if (TryGetKnightshopperPurchase(row, out var currency, out var purchase))
            {
                if (!groups.TryGetValue(currency, out var list))
                {
                    list = [];
                    groups[currency] = list;
                }

                list.Add(purchase);
            }
        }

        foreach (var list in groups.Values)
        {
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        }

        return groups;
    }

    private bool TryGetKnightshopperPurchase(
        ShoppingMaterialRow row,
        out KnightshopperCurrency currency,
        out KnightshopperPurchase purchase)
    {
        purchase = default;
        var itemId = PrimaryItemId(row);
        if (!row.Resolved
            || row.Short == 0
            || itemId == 0
            || !VendorAlternativeUnlocked(row)
            || !(KnightshopperIpc.TryParseCurrency(row.Obtain == "buy" ? row.ObtainVia : row.BuyAlternative, out currency)
                 || (row.Obtain == "buy" && KnightshopperIpc.TryParseCurrency(row.BuyAlternative, out currency))))
        {
            currency = default;
            return false;
        }

        purchase = new(itemId, row.DisplayMaterial, row.Short);
        return true;
    }

    private static bool VendorAlternativeUnlocked(ShoppingMaterialRow row) =>
        row.BuyAlternativeQuest == 0 || IsQuestDone(row.BuyAlternativeQuest);

    private static bool IsQuestDone(uint questId) =>
        questId != 0 && CharacterScope.CurrentContentId != 0 && QuestManager.IsQuestComplete(questId);

    // The provider takes bag inventory targets; the shortfall already accounts for other sources.
    private static (uint ItemId, uint Quantity)[] KnightshopperTargets(IReadOnlyList<KnightshopperPurchase> items) =>
        [.. items.Select(item => (item.ItemId, GetOnCharacterItemCount(item.ItemId) + item.Short))];

    // The shortfall already leaves out what is stored elsewhere, so a Knightshopper that counts it too would buy that much too little.
    private static (uint ItemId, uint Quantity)[] WithStorage((uint ItemId, uint Quantity)[] bagTargets)
    {
        if (!MogVaultIpc.IsReady || !KnightshopperIpc.CountsStorage())
        {
            return bagTargets;
        }

        return [.. bagTargets.Select(target => (target.ItemId, AddStored(target.Quantity, MogVaultIpc.GetOwnedCount(target.ItemId), GetOnCharacterItemCount(target.ItemId))))];
    }

    public static uint AddStored(uint bagTarget, uint owned, uint bags) => bagTarget + (owned > bags ? owned - bags : 0);

    private List<KnightshopperPurchase> GetPhantomArmorPurchases(
        ArmorLine armor, ArmorSet set, ArmorTier tier, RelicOwnership ownership, Func<uint, uint> ownedLookup, Func<uint, uint> available)
    {
        var tierIndex = set.Tiers.IndexOf(tier);
        var missing = Enumerable.Range(0, tier.Pieces)
            .Where(index => !ownership.IsArmorPieceOwned(tier.CollectType, index)
                            && !ArmorCostCalculator.PieceSatisfied(armor, set, tierIndex, index, ownedLookup))
            .ToArray();
        if (missing.Length == 0)
        {
            return [];
        }

        return tier.Label == "Base"
            ? PhantomBasePiecePurchases(tier, missing)
            : PhantomUpgradeMaterialPurchases(armor, tier, missing, available);
    }

    private void DrawPhantomArmorShoppingButton(ArmorLine armor, ArmorSet set, ArmorTier tier, IReadOnlyList<KnightshopperPurchase> purchases)
    {
        if (!KnightshopperIpc.IsReady)
        {
            return;
        }

        DrawKnightshopperSaveButton(KnightshopperCurrency.OccultCrescent, purchases, armor.LineName, $"{set.Name} {tier.Label}",
            tier.Label == "Base" ? MaterialsStrings.SaveMissingPiecesToKnightshopper : MaterialsStrings.SaveUpgradeMaterialsToKnightshopper);
    }

    private static List<KnightshopperPurchase> PhantomBasePiecePurchases(ArmorTier tier, IReadOnlyList<int> missing) =>
    [
        .. missing.Where(index => index < tier.PieceIds.Count)
            .Select(index => tier.PieceIds[index])
            .Where(id => id != 0 && GetOnCharacterItemCount(id) == 0)
            .Distinct()
            .Select(id => new KnightshopperPurchase(id, ItemDisplayNames.Resolve(id, Loc.Format(MaterialsStrings.ItemNumber, id)), 1)),
    ];

    private List<KnightshopperPurchase> PhantomUpgradeMaterialPurchases(
        ArmorLine armor, ArmorTier tier, IReadOnlyList<int> missing, Func<uint, uint> available)
    {
        if (!data.ArmorCosts.TryGetValue(armor.Expansion, out var costs))
        {
            return [];
        }

        List<KnightshopperPurchase> purchases = [];
        foreach (var cost in costs)
        {
            uint itemId = cost.CurrencyId;
            // These materials have direct offers for Knightshopper's supported Occult Crescent currencies.
            if (itemId is not (47864 or 47865 or 51978)
                || cost.CollectType != tier.CollectType)
            {
                continue;
            }

            uint need = missing.Aggregate(0u, (sum, piece) =>
                sum + cost.SlotPrices[piece % ArmorCostCalculator.PiecesPerSet]);
            uint owned = available(itemId);
            if (owned < need)
            {
                purchases.Add(new(itemId, ItemDisplayNames.Resolve(itemId, cost.Currency), need - owned));
            }
        }
        return purchases;
    }
}
