using System.Numerics;
using Dalamud.Game.ClientState.Conditions;

using ECommons;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.GameFunctions;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Fate;
using RelicTracker.IPC;
using FateState = Dalamud.Game.ClientState.Fates.FateState;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace RelicTracker.Runner.Fates;

public sealed unsafe class GameFateWorld(int escortRule, GearRepair gear) : IFateWorld
{
    private const uint BossIcon = 60722;
    private const uint NoNpc = 0xE0000000;
    private readonly HashSet<ushort> noStartNpcLogged = [];

    private const uint DismountGeneralAction = 23;
    private const float TalkReach = 3f;
    private const float HandInReach = 7f;
    private const long AnswerWithinMs = 10_000;

    private long talkedAt = -AnswerWithinMs - 1;

    public bool Repairing() => gear.Update();

    public void StopRepair() => gear.Cancel();

    public uint Territory => Svc.ClientState.TerritoryType;

    public Vector3 PlayerPosition => Svc.Objects.LocalPlayer?.Position ?? Vector3.Zero;

    public int PlayerLevel => Svc.Objects.LocalPlayer?.Level ?? 0;

    public bool Dead => Svc.Objects.LocalPlayer?.IsDead ?? false;

    public bool InCombat => Svc.Condition[ConditionFlag.InCombat];

    public bool BoundByDuty =>
        Svc.Condition[ConditionFlag.BoundByDuty] || Svc.Condition[ConditionFlag.BoundByDuty56] || Svc.Condition[ConditionFlag.BoundByDuty95]
        || (GenericHelpers.TryGetAddonByName<FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase>("ContentsFinderConfirm", out var pop) && pop->IsVisible);

    public IReadOnlyList<FateInfo> Fates =>
    [
        .. Svc.Fates.Where(fate => fate.State is FateState.Running or FateState.Preparing)
            .Select(fate => (Fate: fate, Row: Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Fate>().GetRowOrDefault(fate.FateId)))
            .Select(entry => new FateInfo(
                entry.Fate.FateId, entry.Fate.Position, entry.Fate.Radius, entry.Fate.Level, entry.Fate.TimeRemaining, entry.Fate.Progress,
                entry.Row?.Rule == escortRule, entry.Fate.State == FateState.Preparing, entry.Row?.Icon == BossIcon, entry.Row?.SpecialFate == true)),
    ];

    public ushort CurrentFate
    {
        get
        {
            var manager = FateManager.Instance();
            return manager != null && manager->CurrentFate != null ? manager->CurrentFate->FateId : (ushort)0;
        }
    }

    public string? TravelToZone(uint territory) => MappingTheRealmIpc.TryTravelToTerritory(territory, out var error) ? null : error;

    public string? TravelToFate(uint territory, Vector3 position, float radius, bool includeHeight) =>
        MappingTheRealmIpc.TryTravelToArea(territory, position, radius, out var error, includeHeight, land: true) ? null : error;

    public void FollowEscort(ushort fate, Vector3 spot, float reach, float gap)
    {
        if (Escorted(fate) is not { } npc || !MappingTheRealmIpc.TryApproach(npc.GameObjectId, reach, gap, out _))
        {
            MappingTheRealmIpc.TryWalkTo(Territory, spot, reach, out _, includeHeight: true);
        }
    }

    public Vector3? EscortNpc(ushort fate) => Escorted(fate)?.Position;

    private IBattleNpc? Escorted(ushort fate) =>
        FateNpcs(fate).Where(npc => npc.OwnerId is 0 or NoNpc && !npc.IsHostile())
            .OrderBy(npc => Vector3.Distance(npc.Position, PlayerPosition))
            .FirstOrDefault();

    public bool MobsNear(ushort fate, Vector3 spot, float range) =>
        FateNpcs(fate).Any(npc => npc.IsTargetable && Vector3.Distance(npc.Position, spot) <= range && npc.IsHostile());

    private static IEnumerable<IBattleNpc> FateNpcs(ushort fate) =>
        Svc.Objects.OfType<IBattleNpc>().Where(npc => !npc.IsDead && ((GameObject*)npc.Address)->FateId == fate);

    public bool Travelling => MappingTheRealmIpc.IsTravelling();

    public bool TravelPausing => MappingTheRealmIpc.Pausing;

    public bool TravelIdle => MappingTheRealmIpc.StandingStill && Svc.Objects.LocalPlayer is { IsCasting: false };

    public string? TravelError => MappingTheRealmIpc.RouteError();

    public bool TravelStopped => MappingTheRealmIpc.RouteStopped;

    public void StopTravel() => MappingTheRealmIpc.StopOurs();

    public bool Mounted => Svc.Condition[ConditionFlag.Mounted];

    public void Dismount() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, DismountGeneralAction);

    public string? StartFate(ushort fate)
    {
        if (Svc.Objects.LocalPlayer is not { } player)
        {
            return null;
        }

        if (!InCombat && TravelError is { } failed)
        {
            return failed;
        }

        var motivation = Svc.Fates.FirstOrDefault(active => active.FateId == fate) is { } context ? ((FateContext*)context.Address)->MotivationNpc : 0u;
        // As Automaton's FATE tool finds it: the BattleNpc whose entity ID is the FATE's MotivationNpc.
        if (Svc.Objects.FirstOrDefault(obj => obj.IsTargetable && ((motivation is not (0 or NoNpc) && obj.EntityId == motivation && obj.ObjectKind == ObjectKind.BattleNpc)
                || (obj.ObjectKind == ObjectKind.EventNpc && ((GameObject*)obj.Address)->FateId == fate))) is not { } npc)
        {
            if (MappingTheRealmIpc.IsTravelling() || Svc.Fates.FirstOrDefault(active => active.FateId == fate) is not { } waiting)
            {
                return null;
            }

            if (Vector3.Distance(player.Position, waiting.Position) > waiting.Radius / 2)
            {
                return MappingTheRealmIpc.TryTravelToArea(Territory, waiting.Position, waiting.Radius / 2, out var error, includeHeight: true) ? null : error;
            }

            if (noStartNpcLogged.Add(fate))
            {
                var nearby = Svc.Objects.Where(obj => obj.ObjectKind is ObjectKind.EventNpc or ObjectKind.BattleNpc && Vector3.Distance(obj.Position, player.Position) < 40)
                    .Select(obj => $"{obj.Name} kind {obj.ObjectKind} base {obj.BaseId} entity 0x{obj.EntityId:X} fate {((GameObject*)obj.Address)->FateId} targetable {obj.IsTargetable}");
                Svc.Log.Information($"[Reliquary] FATE {fate}: no start NPC found (motivation 0x{motivation:X}); nearby: {string.Join(" | ", nearby)}");
            }

            return null;
        }

        if (ClickTalk())
        {
            return null;
        }

        if (GenericHelpers.TryGetAddonMaster<AddonMaster.SelectYesno>("SelectYesno", out var question) && question.IsAddonReady)
        {
            if (Environment.TickCount64 - talkedAt <= AnswerWithinMs)
            {
                Svc.Log.Information($"[Reliquary] Starting FATE {fate} at {npc.Name}: \"{question.Text}\"");
                question.Yes();
                talkedAt = Environment.TickCount64;
            }

            return null;
        }

        if (MappingTheRealmIpc.IsTravelling())
        {
            return null;
        }

        if (Vector3.Distance(npc.Position, player.Position) - npc.HitboxRadius - player.HitboxRadius > TalkReach)
        {
            if (npc.ObjectKind == ObjectKind.EventNpc)
            {
                return MappingTheRealmIpc.TryTravelToObject(Territory, npc.Position, npc.BaseId, 0, out var error) ? null : error;
            }

            return MappingTheRealmIpc.TryTravelToArea(Territory, npc.Position, TalkReach - 1, out var areaError, includeHeight: true) ? null : areaError;
        }

        if (Mounted)
        {
            Dismount();
            return null;
        }

        if (!GenericHelpers.IsOccupied())
        {
            Svc.Targets.Target = npc;
            TargetSystem.Instance()->InteractWithObject((GameObject*)npc.Address, false);
            talkedAt = Environment.TickCount64;
        }

        return null;
    }

    public void AnswerFateNpc()
    {
        var handingIn = AtHandInNpc();
        if ((handingIn || Environment.TickCount64 - talkedAt <= AnswerWithinMs) && ClickTalk())
        {
            return;
        }

        if (handingIn && GameTradeWorld.IsRequestOpen)
        {
            talkedAt = Environment.TickCount64;
            var missing = GameTradeWorld.FillOpenRequest();
            Svc.Log.Information($"[Reliquary] FATE {CurrentFate}: handing in items{(missing != 0 ? $", item {missing} isn't in the bags" : string.Empty)}");
        }
    }

    private static bool AtHandInNpc()
    {
        var manager = FateManager.Instance();
        return manager != null && manager->CurrentFate != null && manager->CurrentFate->ObjectiveNpc is var objective and not (0 or NoNpc)
            && Svc.Objects.LocalPlayer is { } player
            && Svc.Objects.FirstOrDefault(obj => obj.EntityId == objective) is { } npc
            && Vector3.Distance(npc.Position, player.Position) - npc.HitboxRadius - player.HitboxRadius <= HandInReach;
    }

    private bool ClickTalk()
    {
        if (!GenericHelpers.TryGetAddonMaster<AddonMaster.Talk>("Talk", out var talk) || !talk.IsAddonReady)
        {
            return false;
        }

        talk.Click();
        talkedAt = Environment.TickCount64;
        return true;
    }

    public string? StartFighting() => BossModIpc.TryActivateFatePreset(out var error) ? null : error;

    public void KeepFighting() => BossModIpc.KeepPreset();

    public void PauseFighting(bool pause) => BossModIpc.PausePreset(pause);

    public void StopFighting() => BossModIpc.DeactivatePreset();

    public void ClearTarget() => Svc.Targets.Target = null;
}
