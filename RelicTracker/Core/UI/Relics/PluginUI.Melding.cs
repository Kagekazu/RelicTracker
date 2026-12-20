using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using RelicTracker.Framework;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Melding;

namespace RelicTracker;

public sealed partial class PluginUI
{
    // The game asks for any crafter at the weapon's level (IDA 0x141050E80, game 2026.11.25).
    private static unsafe bool CanMeld(uint weapon) =>
        UIState.Instance()->IsUnlockLinkUnlocked(GameMeldWorld.MeldingUnlock)
        && Svc.Data.GetExcelSheet<Item>().GetRowOrDefault(weapon) is { } item
        && Enumerable.Range((int)Job.CRP, 8).Any(job => JobLevel((Job)job) >= item.LevelEquip);

    private static StepAction MeldAction(uint weapon, uint materia, int wanted)
    {
        bool Done() => ZodiacProgress.Melded(weapon, materia) >= wanted;
        return RunAction(
            Loc.Format(RelicsStrings.RunnerMeldMateria, $"{wanted:N0} × {ItemDisplayNames.Resolve(materia)}", ItemDisplayNames.Resolve(weapon)),
            () => new MeldRun(new GameMeldWorld(weapon, materia), () => Environment.TickCount64, wanted),
            Done,
            run => run.Failure == MeldFailure.NotCertain ? RelicsStrings.MeldNotCertain : RelicsStrings.MeldFailed);
    }
}
