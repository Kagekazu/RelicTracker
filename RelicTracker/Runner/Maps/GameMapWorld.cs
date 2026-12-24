using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons;
using ECommons.GameFunctions;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using Lumina.Excel.Sheets;
using RelicTracker.IPC;
using RelicTracker.Resources.Relics;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace RelicTracker.Runner.Maps;

public sealed unsafe class GameMapWorld(uint map, uint rank, Func<uint> reward, Func<string, bool> isCofferQuestion) : IMapWorld
{
    private const uint DecipherAction = 1694;
    private const uint DigGeneralAction = 20;
    private const uint DismountGeneralAction = 23;
    private const uint TreasureHuntContent = 0x8009;
    private const float SpotRadius = 5f;
    // Dig finds a coffer within 30 yalms (GeneralAction 20).
    private const float CofferSearch = 35f;
    private const float CofferReach = 2f;

    private (uint Territory, Vector3 Position)? spot;

    public static uint ActiveRank => EventItemManager.Instance() is var manager && manager != null ? manager->GetTreasureHuntRank() : 0;

    public uint Reward => reward();

    public bool MapHeld => MapSlot() is not null;

    public bool MapActive => ActiveRank == rank;

    public bool Dead => Svc.Objects.LocalPlayer?.IsDead ?? false;

    public bool InHunt => Bound;

    public bool Busy => GenericHelpers.IsOccupied() || Svc.Condition[ConditionFlag.Casting] || Svc.Condition[ConditionFlag.BetweenAreas];

    public bool Mounted => Svc.Condition[ConditionFlag.Mounted];

    public bool Threatened => Svc.Condition[ConditionFlag.InCombat] || Guardian() is not null;

    public void Dismount() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, DismountGeneralAction);

    // The game's own Decipher names the map by container and slot (AgentTreasureHunt.ReceiveEvent, IDA 0x140CFBF80).
    public void Decipher()
    {
        if (MapSlot() is { } slot && Svc.Objects.LocalPlayer is { } player)
        {
            ActionManager.Instance()->UseAction(ActionType.Action, DecipherAction, player.GameObjectId, ((uint)slot.Container << 16) | slot.Index);
        }
    }

    public bool Dig() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, DigGeneralAction);

    public string? TravelToSpot() =>
        Spot() is not { } target ? RelicsStrings.MapNoSpot
        : MappingTheRealmIpc.TryTravelToArea(target.Territory, target.Position, SpotRadius, out var error) ? null : error;

    public string? TravelToCoffer() =>
        Coffer() is { } coffer && !MappingTheRealmIpc.TryTravelToArea(Svc.ClientState.TerritoryType, coffer.Position, CofferReach, out var error, includeHeight: true) ? error : null;

    public bool Travelling => MappingTheRealmIpc.IsTravelling();

    public string? TravelError => MappingTheRealmIpc.RouteError();

    public void StopTravel() => MappingTheRealmIpc.StopOurs();

    public bool CofferThere => Coffer() is not null;

    public bool CofferInReach => Coffer() is { } coffer && Svc.Objects.LocalPlayer is { } player
        && Vector3.Distance(coffer.Position, player.Position) - coffer.HitboxRadius - player.HitboxRadius <= CofferReach;

    public void OpenCoffer()
    {
        if (Coffer() is { } coffer)
        {
            Svc.Targets.Target = coffer;
            TargetSystem.Instance()->InteractWithObject((GameObject*)coffer.Address, false);
        }
    }

    public string? QuestionText => Dialog()?.Text;

    public bool IsCofferQuestion(string question) => isCofferQuestion(question);

    public void AnswerYes() => Dialog()?.Yes();

    // The FATE preset level-syncs to a FATE around the coffer, which is deadly against the guardians.
    public string? StartFighting() => BossModIpc.TryActivateLevePreset(out var error) ? null : error;

    public void KeepFighting() => BossModIpc.KeepPreset();

    public void TargetGuardian()
    {
        if (Svc.Targets.Target is not IBattleNpc { IsDead: false } && Guardian() is { } guardian)
        {
            Svc.Targets.Target = guardian;
        }
    }

    public void StopFighting() => BossModIpc.DeactivatePreset();

    public static bool CofferLeftBehind => ActiveRank == 0 && Bound && Svc.Objects.LocalPlayer is { } player && NearestCoffer(player.Position) is not null;

    private static bool Bound => Svc.Condition[ConditionFlag.BoundByDuty] || Svc.Condition[ConditionFlag.BoundByDuty56] || HuntEvent != 0;

    // The game's own Decipher check looks at this event rather than a duty condition (IDA 0x140B06020).
    private static uint HuntEvent => Svc.Objects.LocalPlayer is { } player && ((GameObject*)player.Address)->EventId is var id && (uint)id.ContentId == TreasureHuntContent ? id.Id : 0;

    private static IGameObject? NearestCoffer(Vector3 from) =>
        Svc.Objects.Where(obj => obj.ObjectKind == ObjectKind.Treasure && obj.IsTargetable && Vector3.Distance(obj.Position, from) <= CofferSearch)
            .MinBy(obj => Vector3.Distance(obj.Position, from));

    private static AddonMaster.SelectYesno? Dialog() =>
        GenericHelpers.TryGetAddonMaster<AddonMaster.SelectYesno>("SelectYesno", out var dialog) && dialog.IsAddonReady ? dialog : null;

    private static IBattleNpc? Guardian() =>
        Svc.Objects.LocalPlayer is { } player
            ? Svc.Objects.OfType<IBattleNpc>().FirstOrDefault(npc => (npc.OwnerId == player.EntityId || (HuntEvent != 0 && ((GameObject*)npc.Address)->EventId.Id == HuntEvent)) && npc.IsTargetable && !npc.IsDead && npc.IsHostile())
            : null;

    private IGameObject? Coffer() =>
        Spot() is { } target && target.Territory == Svc.ClientState.TerritoryType ? NearestCoffer(target.Position) : null;

    // Opening the coffer uses the map up, so its spot is kept for the rest of the hunt.
    private (uint Territory, Vector3 Position)? Spot()
    {
        if (spot is null && MapActive
            && Svc.Data.GetSubrowExcelSheet<TreasureSpot>().GetSubrowOrDefault(rank, EventItemManager.Instance()->GetTreasureSpotSubKey())?.Location.ValueNullable is { } level)
        {
            spot = (level.Territory.RowId, new(level.X, level.Y, level.Z));
        }
        else if (spot is null && CofferLeftBehind)
        {
            spot = (Svc.ClientState.TerritoryType, Svc.Objects.LocalPlayer!.Position);
        }

        return spot;
    }

    private (InventoryType Container, uint Index)? MapSlot()
    {
        var manager = InventoryManager.Instance();
        if (manager == null)
        {
            return null;
        }

        foreach (var type in new[] { InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4 })
        {
            var container = manager->GetInventoryContainer(type);
            for (var index = 0; container != null && index < container->Size; index++)
            {
                if (container->GetInventorySlot(index)->ItemId == map)
                {
                    return (type, (uint)index);
                }
            }
        }

        return null;
    }
}
