#if DEBUG
using System.Text;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Text;
using ECommons.GameFunctions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace RelicTracker;

// Temporary: logs what the game shows during leves so the book leve runner can be built. Remove before release.
internal static unsafe class LeveRecorder
{
    private const string Tag = "[Reliquary][LeveRec]";
    private const float ObjectRange = 60f;
    private const long TailMs = 60_000;
    private static readonly string[] Windows = ["GuildLeve", "JournalDetail", "GuildLeveDifficulty", "JournalResult", "SelectYesno", "SelectString", "SelectIconString", "Talk", "Request", "SelectOk"];
    private const uint DefeatMessage = 557;
    private static readonly HashSet<string> CombatChat = ["Action", "Damage", "Miss", "Healing", "GainBuff", "LoseBuff", "GainDebuff", "LoseDebuff"];
    private static readonly HashSet<XivChatType> PlayerChat =
    [
        XivChatType.Say, XivChatType.Shout, XivChatType.Yell, XivChatType.TellIncoming, XivChatType.TellOutgoing, XivChatType.Party, XivChatType.CrossParty,
        XivChatType.Alliance, XivChatType.FreeCompany, XivChatType.NoviceNetwork, XivChatType.PvPTeam,
        XivChatType.Ls1, XivChatType.Ls2, XivChatType.Ls3, XivChatType.Ls4, XivChatType.Ls5, XivChatType.Ls6, XivChatType.Ls7, XivChatType.Ls8,
        XivChatType.CrossLinkShell1, XivChatType.CrossLinkShell2, XivChatType.CrossLinkShell3, XivChatType.CrossLinkShell4,
        XivChatType.CrossLinkShell5, XivChatType.CrossLinkShell6, XivChatType.CrossLinkShell7, XivChatType.CrossLinkShell8,
    ];

    private static long _activeUntil;
    private static long _nextTick;
    private static long _nextObjects;
    private static string _journal = string.Empty;
    private static string _bookLeves = string.Empty;
    private static string _keyItems = string.Empty;
    private static string _director = string.Empty;
    private static string _objects = string.Empty;
    private static string _leveMarker = string.Empty;
    private static readonly Dictionary<string, long> WindowLoggedAt = [];

    public static void Start()
    {
        Svc.Framework.Update += Tick;
        Svc.Chat.ChatMessageUnhandled += OnChat;
        Svc.Chat.LogMessage += OnLogMessage;
        Svc.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, Windows, OnWindow);
        Svc.AddonLifecycle.RegisterListener(AddonEvent.PostRefresh, Windows, OnWindow);
    }

    public static void Stop()
    {
        Svc.Framework.Update -= Tick;
        Svc.Chat.ChatMessageUnhandled -= OnChat;
        Svc.Chat.LogMessage -= OnLogMessage;
        Svc.AddonLifecycle.UnregisterListener(OnWindow);
    }

    private static bool Active => Environment.TickCount64 < _activeUntil;

    private static void Log(string text) => Svc.Log.Information($"{Tag} {text}");

    private static void Tick(Dalamud.Plugin.Services.IFramework framework)
    {
        var now = Environment.TickCount64;
        if (now < _nextTick)
        {
            return;
        }

        _nextTick = now + 1_000;
        try
        {
            LogIfChanged(ref _journal, Journal(), "journal");
            LogIfChanged(ref _bookLeves, ZodiacProgress.CurrentBook() is { } book ? string.Concat(Enumerable.Range(0, 3).Select(index => book.LeveDone(index) ? '1' : '0')) : "none", "book leves");
            var leve = LeveDirector();
            if (leve != null)
            {
                _activeUntil = now + TailMs;
            }

            if (!Active)
            {
                return;
            }

            LogIfChanged(ref _keyItems, KeyItems(), "key items");
            LogIfChanged(ref _director, leve == null ? "none" : Describe(leve), "director");
            LogIfChanged(ref _leveMarker, LeveMarker(), "leve marker");
            var player = Svc.Objects.LocalPlayer;
            if (player != null)
            {
                Log($"player {Position(player.Position)} target {(player.TargetObject is { } target ? Describe(target, player.Position) : "none")} bound {Svc.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.BoundByDuty]}");
                var nearby = Nearby(player.Position);
                if (nearby != _objects || now >= _nextObjects)
                {
                    _objects = nearby;
                    _nextObjects = now + 5_000;
                    Log($"objects{Environment.NewLine}{nearby}");
                }
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, $"{Tag} tick failed");
        }
    }

    private static void LogIfChanged(ref string last, string now, string what)
    {
        if (now != last)
        {
            last = now;
            Log($"{what}: {now}");
        }
    }

    private static string Journal()
    {
        var quests = QuestManager.Instance();
        if (quests == null)
        {
            return string.Empty;
        }

        var held = new StringBuilder($"allowances {quests->NumLeveAllowances};");
        foreach (ref var leve in quests->LeveQuests)
        {
            if (leve.LeveId != 0)
            {
                held.Append($" leve {leve.LeveId} seq {leve.Sequence} flags 0x{leve.Flags:X} seed {leve.LeveSeed} class {leve.ClearClass};");
            }
        }

        return held.ToString();
    }

    private static string KeyItems()
    {
        var container = InventoryManager.Instance() is var manager && manager != null ? manager->GetInventoryContainer(InventoryType.KeyItems) : null;
        if (container == null)
        {
            return string.Empty;
        }

        var items = new StringBuilder();
        for (var slot = 0; slot < container->Size; slot++)
        {
            var item = container->GetInventorySlot(slot);
            if (item != null && item->ItemId != 0)
            {
                items.Append($" {item->ItemId}x{item->Quantity}");
            }
        }

        return items.ToString();
    }

    private static Director* LeveDirector()
    {
        var framework = EventFramework.Instance();
        if (framework == null)
        {
            return null;
        }

        foreach (var entry in framework->DirectorModule.DirectorList)
        {
            var found = entry.Value;
            if (found != null && found->Info.EventId.ContentId is EventHandlerContent.BattleLeveDirector or EventHandlerContent.CompanyLeveDirector or EventHandlerContent.GatheringLeveDirector)
            {
                return found;
            }
        }

        return null;
    }

    private static string LeveMarker()
    {
        var map = &UIState.Instance()->Map;
        var marker = &map->ActiveLevequestMarker;
        var text = new StringBuilder($"objective {marker->ObjectiveId} '{marker->Label}' render {marker->ShouldRender}");
        foreach (var data in marker->MarkerData)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $" | level {data.LevelId} icon {data.IconId} terr {data.TerritoryTypeId} at {Position(data.Position)} r {data.Radius:F1} type {data.MarkerType} data {data.DataId}");
        }

        return text.ToString();
    }

    private static string Describe(Director* found)
    {
        var text = new StringBuilder($"{found->Info.EventId.ContentId} id 0x{found->Info.EventId.Id:X} leve {((LeveDirector*)found)->LeveId} seq {found->Sequence} union {Convert.ToHexString(found->UnionData)} item {found->EventItemId}");
        if (found->Info.EventId.ContentId == EventHandlerContent.BattleLeveDirector)
        {
            text.Append($" rule {((BattleLeveDirector*)found)->Rule}");
        }

        text.Append($" title '{found->Title}' objective '{found->Objective}' relief '{found->ReliefText}' start {found->DirectorStartTimestamp} end {found->DirectorEndTimestamp}");
        foreach (ref var todo in found->DirectorTodos)
        {
            text.Append($" | todo '{todo.Text}' type {todo.Type} {todo.CurrentCount}/{todo.NeededCount} enabled {todo.Enabled} done {todo.Complete}");
        }

        return text.ToString();
    }

    private static string Nearby(System.Numerics.Vector3 from)
    {
        var lines = Svc.Objects
            .Where(obj => obj is not Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter && System.Numerics.Vector3.Distance(obj.Position, from) <= ObjectRange)
            .OrderBy(obj => System.Numerics.Vector3.Distance(obj.Position, from))
            .Select(obj => "  " + Describe(obj, from));
        return string.Join(Environment.NewLine, lines);
    }

    private static string Describe(IGameObject obj, System.Numerics.Vector3 from)
    {
        var native = (GameObject*)obj.Address;
        var hostile = obj is IBattleNpc npc && npc.IsHostile();
        return $"{obj.ObjectKind}/{obj.SubKind} base {obj.BaseId} '{obj.Name}' icon {native->NamePlateIconId} event {native->EventId.ContentId}:0x{native->EventId.Id:X} "
               + $"targetable {obj.IsTargetable} dead {obj.IsDead} hostile {hostile} owner 0x{obj.OwnerId:X} dist {System.Numerics.Vector3.Distance(obj.Position, from):0.0} at {Position(obj.Position)}";
    }

    private static string Position(System.Numerics.Vector3 at) => $"({at.X:0.0}, {at.Y:0.0}, {at.Z:0.0})";

    private static void OnChat(IChatMessage message)
    {
        if (Active && !PlayerChat.Contains(message.LogKind) && !CombatChat.Contains(message.LogKind.ToString()))
        {
            Log($"chat {message.LogKind}: {message.Message.TextValue}");
        }
    }

    private static void OnLogMessage(ILogMessage message)
    {
        if ((Active || LeveDirector() != null) && (message.LogMessageId is < 500 or > 699 || message.LogMessageId == DefeatMessage))
        {
            Log($"logmessage {message.LogMessageId}: {message.FormatLogMessageForDebugging()}");
        }
    }

    private static void OnWindow(AddonEvent type, AddonArgs args)
    {
        var now = Environment.TickCount64;
        if (WindowLoggedAt.TryGetValue(args.AddonName, out var at) && now - at < 1_000)
        {
            return;
        }

        WindowLoggedAt[args.AddonName] = now;
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null)
        {
            return;
        }

        if (args.AddonName is "GuildLeve" or "JournalDetail" || (args.AddonName == "SelectString" && Svc.Targets.Target?.BaseId is 1002398 or 1002401 or 1004348 or 1007069 or 1007070))
        {
            _activeUntil = Math.Max(_activeUntil, now + TailMs);
        }

        if (!Active)
        {
            return;
        }

        var values = new StringBuilder($"window {args.AddonName} {type} count {addon->AtkValuesCount}:");
        if (args.AddonName == "GuildLeve" && addon->AtkValuesCount > 1227)
        {
            var rows = addon->AtkValues[25].UInt;
            values.Append($" rows {rows} selected {addon->AtkValues[1226].Int}");
            for (var row = 0; row < Math.Min(rows, 300u); row++)
            {
                values.Append($" | {addon->AtkValues[626 + (row * 2)].GetValueAsString()} ({addon->AtkValues[627 + (row * 2)].GetValueAsString()}) leve {addon->AtkValues[26 + (row * 2)].UInt >> 4}");
            }
        }
        else
        {
            for (var index = 0; index < Math.Min((int)addon->AtkValuesCount, 80); index++)
            {
                var value = addon->AtkValues[index];
                if (value.Type != 0)
                {
                    values.Append($" [{index}]{value.Type}={value.GetValueAsString()}");
                }
            }
        }

        Log(values.ToString());
    }
}
#endif
