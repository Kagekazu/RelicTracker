using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons;
using ECommons.GameFunctions;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using RelicTracker.IPC;
using Callback = ECommons.Automation.Callback;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace RelicTracker.Runner.Leves;

public sealed unsafe class GameLeveWorld(uint leve, Func<string, bool> isStartWarning, Func<string, bool> isReturnQuestion) : ILeveWorld
{
    private const uint DismountGeneralAction = 23;
    private const uint LeveJournal = 2;
    private const byte Completed = 255;
    private const float StartReach = 10f;
    private const float ObjectReach = 2f;
    // GuildLeveDifficulty: [2] = the lowest difficulty; callback (0, difficulty) starts the leve.
    private const int LowestDifficulty = 2;
    private const uint ProtectionRule = 1;
    private const uint InterceptionRule = 2;
    private const uint BattleHuntRule = 11;
    private const uint BattleGuideRule = 9;
    private const ushort BeckonEmote = 8;
    private const byte GuidingSequence = 2; // before it the marker is still the start area
    private const byte GuardedThing = 9;
    private const uint LeveMobNameplate = 71244;
    private const float MobSearch = 30f;
    private const float FollowerMobSearch = 20f;

    private readonly (uint Territory, Vector3 Position)? start =
        Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Leve>().GetRowOrDefault(leve)?.LevelStart.ValueNullable is { } level
            ? (level.Territory.RowId, new Vector3(level.X, level.Y, level.Z))
            : null;

    private IReadOnlyList<Vector3> ProtectionSpots { get; } =
        CompanyRule(leve) == ProtectionRule && Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.CompanyLeve>().GetRowOrDefault(LeveData(leve)) is { } company
            ?
            [
                .. company.CompanyLeveStruct
                    .Select(entry => Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Level>().GetRowOrDefault(entry.ToDoParam[0]))
                    .Where(level => level is { Type: GuardedThing })
                    .Select(level => new Vector3(level!.Value.X, level.Value.Y, level.Value.Z)),
            ]
            : [];

    private readonly bool intercepts = CompanyRule(leve) == InterceptionRule;
    private readonly bool baits = BattleRule(leve) == BattleHuntRule;
    public bool Guiding { get; } = BattleRule(leve) == BattleGuideRule;

    public IReadOnlyList<Vector3> GuardSpots => ProtectionSpots.Count > 0 ? ProtectionSpots : Guiding || (intercepts && GoalsMet()) ? [] : MarkerSpots();

    public Vector3? Follower => Guided()?.Position;

    public Vector3? GuideGoal => Director() is var director && director != null && director->Sequence >= GuidingSequence && MarkerSpots() is [var goal, ..]
        && (start is not { } area || Vector3.Distance(goal, area.Position) > StartReach) ? goal : null;

    public string? WalkTo(Vector3 spot) =>
        MappingTheRealmIpc.TryWalkTo(Svc.ClientState.TerritoryType, spot, 1f, out var error) ? null : error;

    public void Beckon()
    {
        if (Guided() is { } follower && AgentEmote.Instance() is var agent && agent != null && agent->CanUseEmote(BeckonEmote))
        {
            Svc.Targets.Target = follower;
            agent->ExecuteEmote(BeckonEmote, addToHistory: false, liveUpdateHistory: false);
        }
    }

    private IBattleNpc? Guided()
    {
        var director = Guiding ? Director() : null;
        if (director == null)
        {
            return null;
        }

        var id = director->Info.EventId;
        // A companion chocobo can match here too and was beckoned instead.
        return Svc.Objects.OfType<IBattleNpc>().FirstOrDefault(npc => npc is { IsDead: false, IsTargetable: true, BattleNpcKind: not (BattleNpcSubKind.Buddy or BattleNpcSubKind.Pet) } && !npc.IsHostile()
            && ((GameObject*)npc.Address)->EventId.Id == id.Id);
    }

    private bool GoalsMet()
    {
        var director = Director();
        if (director == null)
        {
            return false;
        }

        var goals = 0;
        foreach (ref var todo in director->DirectorTodos)
        {
            if (todo.Type != TodoType.FractionBar || todo.NeededCount <= 0)
            {
                continue;
            }

            if (todo.CurrentCount < todo.NeededCount)
            {
                return false;
            }

            goals++;
        }

        return goals > 0;
    }

    private static IReadOnlyList<Vector3> MarkerSpots()
    {
        var territory = Svc.ClientState.TerritoryType;
        List<Vector3> spots = [];
        foreach (var data in UIState.Instance()->Map.ActiveLevequestMarker.MarkerData)
        {
            if (data.TerritoryTypeId == territory)
            {
                spots.Add(data.Position);
            }
        }

        return spots;
    }

    private static uint LeveData(uint leve) => Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Leve>().GetRowOrDefault(leve)?.DataId.RowId ?? 0;

    private static uint CompanyRule(uint leve) =>
        Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.CompanyLeve>().GetRowOrDefault(LeveData(leve))?.Rule.RowId ?? 0;

    private static uint BattleRule(uint leve) =>
        Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.BattleLeve>().GetRowOrDefault(LeveData(leve))?.Rule.RowId ?? 0;

    public Vector3 PlayerPosition => Svc.Objects.LocalPlayer?.Position ?? Vector3.Zero;

    public bool LeveMobsNearby => Guiding ? FollowerThreat() is not null
        : Svc.Objects.LocalPlayer is { } player && Svc.Objects.Any(obj => obj is IBattleNpc { IsDead: false, IsTargetable: true }
            && ((GameObject*)obj.Address)->NamePlateIconId == LeveMobNameplate && Vector3.Distance(obj.Position, player.Position) <= MobSearch);

    private IBattleNpc? FollowerThreat() => Guided() is not { } follower ? null
        : Svc.Objects.OfType<IBattleNpc>()
            .Where(npc => npc is { IsDead: false, IsTargetable: true } && npc.IsHostile() && Vector3.Distance(npc.Position, follower.Position) <= FollowerMobSearch
                && (npc.TargetObjectId == follower.GameObjectId || ((GameObject*)npc.Address)->NamePlateIconId == LeveMobNameplate))
            .OrderByDescending(npc => npc.TargetObjectId == follower.GameObjectId)
            .ThenBy(npc => Vector3.Distance(npc.Position, follower.Position))
            .FirstOrDefault();

    public string? TravelToSpot(Vector3 spot) =>
        MappingTheRealmIpc.TryTravelToArea(Svc.ClientState.TerritoryType, spot, LeveRun.SpotReach - 1, out var error, includeHeight: true) ? null : error;

    public bool Held => GameLeveBoard.Held(leve);

    public bool Complete => QuestManager.Instance() is var quests && quests != null && quests->GetLeveQuestById((ushort)leve) is var work && work != null && work->Sequence == Completed;

    public bool Running => Director() != null;

    public bool Dead => Svc.Objects.LocalPlayer?.IsDead ?? false;

    public bool InCombat => Svc.Condition[ConditionFlag.InCombat];

    public bool Mounted => Svc.Condition[ConditionFlag.Mounted];

    public void Dismount() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, DismountGeneralAction);

    public bool AtStart => start is { } spot && Svc.ClientState.TerritoryType == spot.Territory && Svc.Objects.LocalPlayer is { } player
        && Vector3.Distance(player.Position, spot.Position) <= StartReach * 1.5f;

    public string? TravelToStart() =>
        start is not { } spot ? "no leve area" : MappingTheRealmIpc.TryTravelToArea(spot.Territory, spot.Position, StartReach, out var error, includeHeight: true) ? null : error;

    public bool Travelling => MappingTheRealmIpc.IsTravelling();

    public string? TravelError => MappingTheRealmIpc.RouteError();

    public bool TravelStopped => MappingTheRealmIpc.RouteStopped;

    public void StopTravel() => MappingTheRealmIpc.StopOurs();

    public void Initiate()
    {
        if (Question() is { } question)
        {
            if (isStartWarning(question.Text))
            {
                question.Yes();
            }
        }
        else if (GenericHelpers.TryGetAddonByName<AtkUnitBase>("GuildLeveDifficulty", out var difficulty) && GenericHelpers.IsAddonReady(difficulty)
            && difficulty->AtkValuesCount > LowestDifficulty)
        {
            Callback.Fire(difficulty, true, 0, (int)difficulty->AtkValues[LowestDifficulty].UInt);
        }
        else if (ShowsThisLeve() && GenericHelpers.TryGetAddonMaster<AddonMaster.JournalDetail>("JournalDetail", out var detail) && detail.IsAddonReady)
        {
            if (detail.CanInitiate)
            {
                detail.Initiate();
            }
        }
        else
        {
            AgentQuestJournal.Instance()->OpenForQuest(leve, LeveJournal);
        }
    }

    public string? StartFighting() => BossModIpc.TryActivateLevePreset(out var error) ? null : error;

    public void KeepFighting()
    {
        // Boss Mod won't pick a mob while the object clicked last is still the target.
        if (InCombat && Svc.Targets.Target is { ObjectKind: ObjectKind.EventObj })
        {
            Svc.Targets.Target = null;
        }

        if (Guiding && !(Svc.Targets.Target is IBattleNpc { IsDead: false } target && target.IsHostile()))
        {
            Svc.Targets.Target = FollowerThreat();
        }

        BossModIpc.KeepPreset();
    }

    public void PauseFighting(bool pause) => BossModIpc.PausePreset(pause);

    public void StopFighting() => BossModIpc.DeactivatePreset();

    private uint Bait() => Director() is var director && director != null ? director->EventItemId : 0;

    public bool ObjectWaiting => LeveObject() is not null && (!baits || (Bait() != 0 && !LeveMobsNearby));

    public bool ObjectInReach => LeveObject() is { } target && Svc.Objects.LocalPlayer is { } player
        && Vector3.Distance(target.Position, player.Position) - target.HitboxRadius - player.HitboxRadius <= ObjectReach;

    public string? TravelToObject() =>
        LeveObject() is { } target && Svc.Objects.LocalPlayer is { } player && !MappingTheRealmIpc.TryTravelToObject(Svc.ClientState.TerritoryType, target.Position, target.BaseId,
            (ObjectReach / 2) + target.HitboxRadius + player.HitboxRadius, out var error) ? error : null;

    public void UseObject()
    {
        if (LeveObject() is { } target)
        {
            Svc.Targets.Target = target;
            if (!baits)
            {
                TargetSystem.Instance()->InteractWithObject((GameObject*)target.Address, false);
            }
            else if (Svc.Objects.LocalPlayer is { IsCasting: false })
            {
                AgentInventoryContext.Instance()->UseItem(Bait());
            }
        }
    }

    public bool ReturnOffered => Question() is { } question && isReturnQuestion(question.Text);

    public void AcceptReturn() => Question()?.Yes();

    // An open journal page can belong to another leve, which Initiate would start instead.
    private bool ShowsThisLeve() => AgentQuestJournal.Instance() is var journal && journal != null
        && journal->SelectedQuestType == LeveJournal && journal->SelectedQuestId == leve;

    private Director* Director()
    {
        var framework = EventFramework.Instance();
        if (framework == null)
        {
            return null;
        }

        foreach (var entry in framework->DirectorModule.DirectorList)
        {
            var found = entry.Value;
            if (found != null && found->Info.EventId.ContentId is EventHandlerContent.BattleLeveDirector or EventHandlerContent.CompanyLeveDirector
                && ((LeveDirector*)found)->LeveId == leve)
            {
                return found;
            }
        }

        return null;
    }

    private IGameObject? LeveObject()
    {
        var director = Director();
        if (director == null || Svc.Objects.LocalPlayer is not { } player)
        {
            return null;
        }

        var id = director->Info.EventId;
        return Svc.Objects.Where(obj => obj.ObjectKind == ObjectKind.EventObj && obj.IsTargetable
                && ((GameObject*)obj.Address)->EventId.Id == id.Id)
            .MinBy(obj => Vector3.Distance(obj.Position, player.Position));
    }

    private static AddonMaster.SelectYesno? Question() =>
        GenericHelpers.TryGetAddonMaster<AddonMaster.SelectYesno>("SelectYesno", out var dialog) && dialog.IsAddonReady ? dialog : null;
}
