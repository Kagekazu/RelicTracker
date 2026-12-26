using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const uint AetherialReductionUnlock = 256; // GeneralAction 21

    private readonly record struct DropPick(DropDuty Duty, Job Job, int Gearset);

    private DropPick? PickDropDuty(uint item, Job relicJob, IReadOnlySet<uint>? failed = null)
    {
        if (!AutoDutyIpc.IsReady || catalog.Farming?.Duties.GetValueOrDefault(item) is not { } duties)
        {
            return null;
        }

        DropDuty[] open = [.. duties.Where(duty => failed?.Contains(duty.Content) != true && IsDutyUnlocked(duty.Content) && AutoDutyIpc.HasPath(duty.Territory))];
        // The relic quests warn that progress can stop on another job.
        foreach (var (job, gearset, itemLevel) in DutyGearsets().OrderByDescending(set => set.Job == relicJob))
        {
            if (open.FirstOrDefault(duty => duty.Level <= JobLevel(job) && duty.ItemLevel <= itemLevel) is { } duty)
            {
                return new(duty, job, gearset);
            }
        }

        return null;
    }

    private StepAction DropDutyAction(uint item, string name, Job relicJob, Func<uint> remaining, bool otherSource)
    {
        HashSet<uint> failed = [];
        (uint Duty, int Before)? lastRun = null;
        int Held() => (int)GetOnCharacterItemCount(item);

        // A duty that gave nothing counts as progress, so the loop goes on with the next one instead of stopping.
        int Progress()
        {
            var now = Held();
            if (lastRun is var (content, before))
            {
                RunnerLog($"Duty {content} gave {now - before} x item {item}");
                if (now <= before)
                {
                    failed.Add(content);
                }
            }

            lastRun = null;
            return now + failed.Count;
        }

        (List<StepAction> Actions, List<ManualStep> Manual) Plan()
        {
            if (PickDropDuty(item, relicJob, failed) is not { } pick)
            {
                return ([], [Loc.Format(RelicsStrings.DutiesGaveNothing, name)]);
            }

            List<StepAction> actions = [];
            AddDutyGearset(actions, pick.Job, pick.Gearset);
            AddRepair(actions);
            var ran = false;
            actions.Add(new(
                Loc.Format(RelicsStrings.RunnerBookDungeon, DutyName(pick.Duty.Content)),
                () =>
                {
                    ran = true;
                    lastRun = (pick.Duty.Content, Held());
                    return AutoDutyIpc.TryRun(pick.Duty.Territory, pick.Duty.Mode, false, out var error) ? null : error;
                },
                DutyBusy(() => lastRun is var (_, before) && Held() <= before),
                () => ran && !LeavingDuty() && !AutoDutyIpc.IsRunningOurs(),
                AutoDutyIpc.StopOurs));
            return (actions, []);
        }

        var farm = RunAction(
            Loc.Format(RelicsStrings.RunnerFarmDuties, name),
            () =>
            {
                failed.Clear();
                lastRun = null;
                return new ProgressLoop(() => Environment.TickCount64, () => remaining() == 0, Progress, Plan);
            },
            () => remaining() == 0 || (otherSource && failed.Count > 0 && PickDropDuty(item, relicJob, failed) is null),
            LoopOutcome,
            loop => loop.CurrentLabel);
        return farm with { Duty = PickDropDuty(item, relicJob)?.Duty.Content ?? 0 };
    }

    // The drops only appear while their quest is active, so it is accepted before the farming starts.
    private bool DropQuestReachable(uint quest, StepQuests? quests, IReadOnlySet<uint> materialQuests) =>
        QuestionableIpc.CanStart(quest)
        || (quests is not null && QuestionableIpc.IsReady
            && OpenPrerequisites(quests).TakeWhile(id => id != quest).ToList() is { Count: > 0 } before
            && !before.Any(materialQuests.Contains));

    private static StepAction AcceptQuestAction(uint quest, bool toLastStep) => QuestAction(quest, RelicsStrings.RunnerDoQuest,
        () => toLastStep ? QuestSequence(quest) == byte.MaxValue : IsQuestAccepted(quest + 65536u), true);

    private unsafe ExchangeComponent? ReducedComponent(RelicLine line, string stepName, int slot, uint collectable) =>
        UIState.Instance()->IsUnlockLinkUnlocked(AetherialReductionUnlock) && ExchangeSourceFor(line, stepName, slot, [collectable]) is var (component, _)
        && GatherChillIpc.IsReady && GatherChillIpc.CanGather(component.Item) ? component : null;
}
