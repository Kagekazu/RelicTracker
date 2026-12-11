using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

// Cosmic tools: ICE runs the class's relic missions and the Researchingway turn-in up to the tier's tool stage.
// Stages, zones and cap quests from the game (WKSResearchModule, WKSCosmoToolDataAmount, quest-gated caps).
public sealed partial class PluginUI
{
    private const string CosmicLine = "Cosmic Tools";
    private const uint CosmicHomecoming = 70789;
    private const uint FirstCrafterOrGatherer = 8;
    private const uint LastCrafterOrGatherer = 18;
    // Per tier (Cosmic, Stellar, Hyper, Stars): the tool's stage, the zone whose missions give its newest research type,
    // and the quest that raises the stage cap to it (the first tier needs none).
    private static readonly int[] CosmicStages = [9, 14, 17, 20];
    private static readonly uint[] CosmicZones = [1237, 1291, 1310, 1319];
    private static readonly uint[] CosmicCapQuests = [0, 70945, 70984, 71019];

    private (List<StepAction> Actions, List<string> Manual) PlanCosmic(RelicLine line, string stepName, int slot)
    {
        List<StepAction> actions = [];
        List<string> manual = [];
        var tier = line.Steps.IndexOf(stepName);
        if (tier < 0 || tier >= CosmicStages.Length || slot >= line.JobList.Count)
        {
            return (actions, manual);
        }

        var job = line.JobList[slot];
        bool StepDone()
        {
            InvalidateOwnershipCache();
            return GetOwnership().IsStepDoneOrManual(line, slot, tier);
        }

        // The first prototype comes from A Cosmic Homecoming; each cap quest opens the next tier.
        var quest = tier == 0 ? CosmicHomecoming : CosmicCapQuests[tier];
        if (!QuestManager.IsQuestComplete(quest))
        {
            var questId = quest - 65536u;
            if (QuestionableIpc.IsReady && QuestionableIpc.HasPath(questId))
            {
                actions.Add(QuestAction(questId, RelicsStrings.RunnerDoQuest, () => QuestManager.IsQuestComplete(quest)));
            }
            else
            {
                manual.Add(Loc.Format(RelicsStrings.RunnerDoQuest, QuestName(questId)));
                return (actions, manual);
            }
        }

        if (!IceIpc.IsReady || !MappingTheRealmIpc.IsReady)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, Loc.Format(RelicsStrings.RunnerCosmicRun, GameText.Job(job)),
                !IceIpc.IsReady ? "Ice's Cosmic Exploration" : "MappingTheRealm"));
            return (actions, manual);
        }

        if (BattleGearsetJob() is not (var battleJob and > 0))
        {
            manual.Add(RelicsStrings.CosmicNeedsBattleGearset);
            return (actions, manual);
        }

        if (GearsetFor(job) is not (var gearset and >= 0))
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNoGearsetFor, GameText.Job(job)));
            return (actions, manual);
        }

        var zone = CosmicZones[tier];
        actions.Add(TravelAction(zone, StepDone));
        if (!string.Equals(EnglishJobs.Current, job, StringComparison.OrdinalIgnoreCase))
        {
            actions.Add(SwitchJobAction(job, gearset));
        }

        var classJob = FirstCrafterOrGatherer + (uint)slot;
        var stage = CosmicStages[tier];
        actions.Add(new(
            Loc.Format(RelicsStrings.RunnerCosmicRun, GameText.Job(job)),
            () => IceIpc.TryStartRelicRun(classJob, stage, battleJob, out var error) ? null : error,
            IceIpc.IsRunningOurs,
            StepDone,
            IceIpc.StopOurs,
            null,
            IceIpc.Status));
        return (actions, manual);
    }

    // ICE swaps to this job for the turn-in, because the tool can't be handed in while equipped.
    private static unsafe uint BattleGearsetJob()
    {
        var module = RaptureGearsetModule.Instance();
        if (module == null)
        {
            return 0;
        }

        foreach (ref var entry in module->Entries)
        {
            if (module->IsValidGearset(entry.Id) && entry.ClassJob != 0
                && (entry.ClassJob < FirstCrafterOrGatherer || entry.ClassJob > LastCrafterOrGatherer))
            {
                return entry.ClassJob;
            }
        }

        return 0;
    }
}
