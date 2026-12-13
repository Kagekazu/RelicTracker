using Dalamud.Game.ClientState.Conditions;
using ECommons;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using RelicTracker.IPC;

namespace RelicTracker.Runner.Occult;

public sealed unsafe class GameOccultWorld(uint quest, string content, uint[] fates, uint[] criticalEncounters) : IOccultWorld
{
    public uint Territory => Svc.ClientState.TerritoryType;

    public bool QuestAccepted
    {
        get
        {
            var manager = QuestManager.Instance();
            return manager != null && manager->IsQuestAccepted(quest);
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

    // Text node 0x31 holds the duty name (AddonContentsFinderConfirm.OnSetup, IDA 0x14126C620).
    private AtkUnitBase* OurPop()
    {
        if (!GenericHelpers.TryGetAddonByName<AtkUnitBase>("ContentsFinderConfirm", out var pop) || !GenericHelpers.IsAddonReady(pop))
        {
            return null;
        }

        var name = pop->GetTextNodeById(0x31);
        return name != null && name->NodeText.ToString().Contains(content, StringComparison.OrdinalIgnoreCase) ? pop : null;
    }

    public bool FarmReady => BocchiIpc.CanFarmHere();

    public string? StartFarm() => BocchiIpc.TryStartFarm(fates, criticalEncounters, out var error) ? null : error;

    public bool Farming => BocchiIpc.IsFarming();

    public void StopFarm() => BocchiIpc.StopOurs();
}
