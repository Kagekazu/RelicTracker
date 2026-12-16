using System.Numerics;
using Dalamud.Game.ClientState.Conditions;

using ECommons;
using Dalamud.Game.ClientState.Objects.Enums;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Fate;
using RelicTracker.IPC;
using FateState = Dalamud.Game.ClientState.Fates.FateState;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace RelicTracker.Runner.Fates;

public sealed unsafe class GameFateWorld(int escortRule) : IFateWorld
{
    private const uint DismountGeneralAction = 23;
    private const float TalkReach = 3f;
    private const long AnswerWithinMs = 10_000;

    private long talkedAt = long.MinValue;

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
        .. Svc.Fates.Where(fate => fate.State is FateState.Running or FateState.Preparing).Select(fate => new FateInfo(
            fate.FateId, fate.Position, fate.Radius, fate.Level, fate.TimeRemaining, fate.Progress,
            Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Fate>().GetRowOrDefault(fate.FateId)?.Rule == escortRule, fate.State == FateState.Preparing)),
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

    public string? TravelToFate(uint territory, Vector3 position, float radius) =>
        MappingTheRealmIpc.TryTravelToArea(territory, position, radius, out var error) ? null : error;

    public bool Travelling => MappingTheRealmIpc.IsTravelling();

    public string? TravelError => MappingTheRealmIpc.RouteError();

    public void StopTravel() => MappingTheRealmIpc.StopOurs();

    public bool Mounted => Svc.Condition[ConditionFlag.Mounted];

    public void Dismount() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, DismountGeneralAction);

    // A FATE waiting for its NPC: walk up, talk, and confirm the yes/no that follows the talk.
    public string? StartFate(ushort fate)
    {
        if (Svc.Objects.LocalPlayer is not { } player
            || Svc.Objects.FirstOrDefault(obj => obj.ObjectKind == ObjectKind.EventNpc && obj.IsTargetable && ((GameObject*)obj.Address)->FateId == fate) is not { } npc)
        {
            return null;
        }

        if (GenericHelpers.TryGetAddonMaster<AddonMaster.SelectYesno>("SelectYesno", out var question) && question.IsAddonReady)
        {
            if (Environment.TickCount64 - talkedAt <= AnswerWithinMs)
            {
                Svc.Log.Information($"[Reliquary] Starting FATE {fate} at {npc.Name}: \"{question.Text}\"");
                question.Yes();
            }

            return null;
        }

        if (MappingTheRealmIpc.IsTravelling())
        {
            return null;
        }

        if (Vector3.Distance(npc.Position, player.Position) - npc.HitboxRadius - player.HitboxRadius > TalkReach)
        {
            return MappingTheRealmIpc.TryTravelToArea(Territory, npc.Position, TalkReach - 1, out var error) ? null : error;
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

    public string? StartFighting() => BossModIpc.TryActivateFatePreset(out var error) ? null : error;

    public void KeepFighting() => BossModIpc.KeepPreset();

    public void StopFighting() => BossModIpc.DeactivatePreset();
}
