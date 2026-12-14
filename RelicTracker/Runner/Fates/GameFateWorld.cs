using System.Numerics;
using Dalamud.Game.ClientState.Conditions;

using ECommons;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Fate;
using RelicTracker.IPC;

namespace RelicTracker.Runner.Fates;

public sealed unsafe class GameFateWorld(int escortRule) : IFateWorld
{
    private const uint DismountGeneralAction = 23;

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
        .. Svc.Fates.Where(fate => fate.State == Dalamud.Game.ClientState.Fates.FateState.Running).Select(fate => new FateInfo(
            fate.FateId, fate.Position, fate.Radius, fate.Level, fate.TimeRemaining, fate.Progress,
            Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Fate>().GetRowOrDefault(fate.FateId)?.Rule == escortRule)),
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

    public string? StartFighting() => BossModIpc.TryActivateFatePreset(out var error) ? null : error;

    public void KeepFighting() => BossModIpc.KeepFatePreset();

    public void StopFighting() => BossModIpc.DeactivateFatePreset();
}
