using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

// Nexus light and Zeta Mahatma: run the chosen duty with the weapon equipped, one run per round, while the value rises.
public sealed partial class PluginUI
{
    private const uint PoeticsPerMahatma = 50;
    private const uint HolyShieldNovus = 7872;
    private const uint AvailableMahatmaRow = 27;
    private const uint BuyMahatmaRow = 6;

    private StepAction GrindAction(
        string label, uint weapon, string job, Func<int> progress, Func<bool> complete, Func<List<StepAction>, List<string>, bool> ready, uint offHand = 0, GrindDuty? duty = null)
    {
        return RunAction(
            label,
            () => new ProgressLoop(() => Environment.TickCount64, complete, progress, () => PlanGrindRound(weapon, job, ready, offHand, duty ?? ZodiacDuty())),
            complete,
            LoopOutcome);
    }

    private GrindDuty? ZodiacDuty() => catalog.Grind is { Duties.Count: > 0 } grind
        ? grind.Duties.FirstOrDefault(entry => entry.Content == config.ZodiacGrindContent) ?? grind.Duties[0]
        : null;

    // `ready` plans or lists anything that has to happen before a run counts (buying the next Mahatma) and says whether to run.
    private (List<StepAction> Actions, List<string> Manual) PlanGrindRound(
        uint weapon, string job, Func<List<StepAction>, List<string>, bool> ready, uint offHand, GrindDuty? duty)
    {
        List<StepAction> actions = [];
        List<string> manual = [];
        if (!ready(actions, manual) || !PlanJobAndWeapon(job, weapon, actions, manual) || duty is null)
        {
            return (actions, manual);
        }

        if (offHand != 0 && Equipped(OffHand) != offHand)
        {
            actions.Add(EquipOffHandAction(offHand));
        }

        var ran = false;
        if (PlanDuty(duty.Content, duty.Territory, duty.Level, duty.ContentType, () => ran && !AutoDutyIpc.IsRunningOurs(), actions, manual) && actions[^1] is { } run)
        {
            actions[^1] = run with
            {
                Start = () =>
                {
                    ran = true;
                    return run.Start();
                },
            };
        }

        return (actions, manual);
    }

    // A run only awakens a Mahatma that isn't full yet; a full one (or none) means buying the next from Remon first.
    private Func<List<StepAction>, List<string>, bool> MahatmaReady(uint zodiac, string job) => (actions, manual) =>
    {
        if (!ZodiacProgress.NeedsMahatma(ZodiacProgress.MahatmaValue(zodiac)))
        {
            return true;
        }

        if (PoeticsHeld() < PoeticsPerMahatma && PlanTomestoneRun(PoeticsTomestone, actions))
        {
            return false;
        }

        if (!IsOnJob(job) && !PlanJobAndWeapon(job, zodiac, actions, manual))
        {
            return false;
        }

        if (BuyMahatmaAction(zodiac, manual) is { } buy)
        {
            actions.Add(buy);
        }

        return false;
    };

    // Remon's script (MagiciteShop): weapon list, then the 12 Mahatma (pick "(Available)", row 27), then the yes/no (row 6).
    private StepAction? BuyMahatmaAction(uint zodiac, List<string> manual)
    {
        if (catalog.Grind?.Mahatma is not { } shop)
        {
            manual.Add(RelicsStrings.ZodiacBuyMahatma);
            return null;
        }

        if (MissingForTalk() is { } missing)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, RelicsStrings.ZodiacBuyMahatma, missing));
            return null;
        }

        if (PoeticsHeld() < PoeticsPerMahatma)
        {
            manual.Add(RelicsStrings.ZodiacNeedPoeticsMahatma);
            return null;
        }

        var exchange = SheetText<Lumina.Excel.Sheets.CustomTalk>(shop.CustomTalk, row => row.MainOption);
        var weaponName = SheetText<Lumina.Excel.Sheets.Item>(zodiac, row => row.Name);
        var available = ScriptRow(shop.Script, AvailableMahatmaRow);
        var question = ScriptRow(shop.Script, BuyMahatmaRow);
        if (exchange.Length == 0 || weaponName.Length == 0 || available is null || question is null)
        {
            manual.Add(RelicsStrings.ZodiacBuyMahatma);
            return null;
        }

        bool IsMenuEntry(string entry) =>
            string.Equals(entry, exchange, StringComparison.OrdinalIgnoreCase) || TextMatches(available.Value, entry);

        int? before = null;
        bool Bought() => MahatmaProgress(zodiac) > before;
        return RunAction(
            RelicsStrings.ZodiacBuyMahatma,
            () =>
            {
                before = MahatmaProgress(zodiac);
                return new TalkTrade(new GameTradeWorld(shop.Npc, shop.Territory, skipTalk: true), () => Environment.TickCount64,
                    IsMenuEntry, weaponName, shown => TextMatches(question.Value, shown), Bought);
            },
            Bought,
            run => TalkFailureText(run, weaponName));
    }

    private static int LightProgress(uint novus) => ZodiacProgress.Light(novus) ?? 0;

    // Rises with the first purchase (the relic flag), every resonance point and every later Mahatma (value jumps to the next 500).
    private static int MahatmaProgress(uint zodiac) => ZodiacProgress.MahatmaValue(zodiac) is { } value ? value + 1 : 0;
}
