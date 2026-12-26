using Dalamud.Game.ClientState.Conditions;
using ECommons;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using RelicTracker.IPC;

namespace RelicTracker.Runner.Occult;

public sealed unsafe class GameOccultWorld(uint quest, uint content, uint[] fates, uint[] criticalEncounters) : IOccultWorld
{
    private uint? otherPopLogged;

    public uint Territory => Svc.ClientState.TerritoryType;

    public bool QuestAccepted
    {
        get
        {
            var manager = QuestManager.Instance();
            return quest == 0 || (manager != null && manager->IsQuestAccepted(quest));
        }
    }

    public string? StartQuest() => QuestionableIpc.TryStart(quest - 65536u, out var error) ? null : error;

    public bool QuestRunning => QuestionableIpc.IsRunning();

    public void StopQuest() => QuestionableIpc.StopOurs();

    public bool Queued => Svc.Condition[ConditionFlag.InDutyQueue] || Svc.Condition[ConditionFlag.WaitingForDutyFinder];

    public void LeaveQueue()
    {
        if (ContentsFinder.Instance() is var finder && finder != null)
        {
            finder->QueueInfo.CancelQueue();
        }
    }

    public bool PopShown => OurPop() != null;

    public void Commence()
    {
        if (OurPop() is var pop && pop != null)
        {
            new AddonMaster.ContentsFinderConfirm(pop).Commence();
        }
    }

    private AtkUnitBase* OurPop()
    {
        if (!GenericHelpers.TryGetAddonByName<AtkUnitBase>("ContentsFinderConfirm", out var pop) || !GenericHelpers.IsAddonReady(pop))
        {
            return null;
        }

        var finder = ContentsFinder.Instance();
        if (finder == null)
        {
            return null;
        }

        var popped = finder->QueueInfo.PoppedQueueEntry;
        if (popped.ContentType == ContentsType.Regular && popped.Id == content)
        {
            return pop;
        }

        if (otherPopLogged != popped.Id)
        {
            otherPopLogged = popped.Id;
            Svc.Log.Information($"[Reliquary] Another duty popped: {popped.ContentType} {popped.Id}, waiting for {content}");
        }

        return null;
    }

    public bool FarmReady => BocchiIpc.CanFarmHere();

    public string? StartFarm() => BocchiIpc.TryStartFarm(fates, criticalEncounters, out var error) ? null : error;

    public bool Farming => BocchiIpc.IsFarming();

    public void StopFarm() => BocchiIpc.StopOurs();
}
