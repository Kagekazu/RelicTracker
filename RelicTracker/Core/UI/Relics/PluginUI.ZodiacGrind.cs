using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const uint PoeticsPerMahatma = 50;
    private const uint HolyShieldNovus = 7872;
    private const uint AvailableMahatmaRow = 27;
    private const uint BuyMahatmaRow = 6;

    private StepAction GrindAction(
        string label, uint weapon, string job, Func<int> progress, Func<bool> complete, Func<List<StepAction>, List<string>, bool> ready, Func<string?> status,
        uint offHand = 0, GrindDuty? duty = null)
    {
        return RunAction(
            label,
            () => new ProgressLoop(() => Environment.TickCount64, complete, progress, () => PlanGrindRound(weapon, job, ready, offHand, duty ?? ZodiacDuty())),
            complete,
            LoopOutcome,
            loop => status() is { } filled ? loop.CurrentLabel is { } now ? $"{now} ({filled})" : filled : loop.CurrentLabel);
    }

    private GrindDuty? ZodiacDuty() => catalog.Grind is { Duties.Count: > 0 } grind
        ? grind.Duties.FirstOrDefault(entry => entry.Content == config.ZodiacGrindContent) ?? grind.Duties[0]
        : null;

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
                    IsMenuEntry, weaponName, shown => TextMatches(question.Value, shown), Bought, menuHandler: shop.CustomTalk);
            },
            Bought,
            run => TalkFailureText(run, weaponName));
    }

    private static string LightText(uint novus, uint shield = 0) =>
        Loc.Format(RelicsStrings.ZodiacLight, LightProgress(novus) + (shield == 0 ? 0 : LightProgress(shield)), ZodiacProgress.FullLight * (shield == 0 ? 1 : 2));

    private static string? MahatmaText(uint zodiac) => ZodiacProgress.Mahatma(zodiac) is not { } mahatma ? null
        : mahatma.Complete ? RelicsStrings.ZodiacMahatmaComplete
        : Loc.Format(RelicsStrings.ZodiacMahatma, mahatma.Mahatma, ZodiacProgress.MahatmaCount, mahatma.Resonance, ZodiacProgress.ResonancePerMahatma);

    private static int LightProgress(uint novus) => ZodiacProgress.Light(novus) ?? 0;

    private static int MahatmaProgress(uint zodiac) => ZodiacProgress.MahatmaValue(zodiac) is { } value ? value + 1 : 0;
}
