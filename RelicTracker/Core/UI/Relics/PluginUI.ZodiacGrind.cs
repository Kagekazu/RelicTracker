using ECommons.ExcelServices;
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
        string label, uint weapon, Job job, Func<int> progress, Func<bool> complete, Func<List<StepAction>, List<ManualStep>, bool> ready, Func<string?> status,
        uint offHand = 0, GrindDuty? duty = null, bool mahatma = false)
    {
        HashSet<uint> failed = [];
        (uint Duty, int Before)? lastRun = null;

        // A duty that gave nothing counts as progress, so the loop goes on with the next one instead of stopping.
        int Progress()
        {
            var now = progress();
            if (lastRun is var (content, before) && now <= before && duty is null && config.ZodiacGrindContent == 0 && failed.Add(content))
            {
                RunnerLog($"Duty {content} gave nothing, trying the next one");
            }

            lastRun = null;
            return now + failed.Count;
        }

        var farm = RunAction(
            label,
            () =>
            {
                failed.Clear();
                lastRun = null;
                return new ProgressLoop(() => Environment.TickCount64, complete, Progress,
                    () => PlanGrindRound(weapon, job, ready, offHand, duty ?? ZodiacDuty(job, mahatma, failed), content => lastRun = (content, progress())));
            },
            complete,
            LoopOutcome,
            loop => status() is { } filled ? loop.CurrentLabel is { } now ? $"{now} ({filled})" : filled : loop.CurrentLabel);
        return farm with { Duty = (duty ?? ZodiacDuty(job, mahatma, failed))?.Content ?? 0 };
    }

    private GrindDuty? ZodiacDuty(Job job, bool mahatma, IReadOnlySet<uint> failed)
    {
        GrindDuty? Duty(uint content) => catalog.Grind?.Duties.FirstOrDefault(entry => entry.Content == content);
        return Duty(config.ZodiacGrindContent) ?? Duty(LightDuties.Pick(JobLevel(job), mahatma, failed,
            content => Duty(content) is { } duty && IsDutyUnlocked(content) && AutoDutyIpc.HasPath(duty.Territory)));
    }

    private (List<StepAction> Actions, List<ManualStep> Manual) PlanGrindRound(
        uint weapon, Job job, Func<List<StepAction>, List<ManualStep>, bool> ready, uint offHand, GrindDuty? duty, Action<uint> started)
    {
        List<StepAction> actions = [];
        List<ManualStep> manual = [];
        if (!ready(actions, manual) || !PlanJobAndWeapon(job, weapon, actions, manual) || duty is null)
        {
            return (actions, manual);
        }

        if (offHand != 0 && Equipped(OffHand) != offHand)
        {
            actions.Add(EquipOffHandAction(offHand));
        }

        var ran = false;
        if (PlanDuty(duty.Content, duty.Territory, duty.Level, duty.ContentType, () => ran && !AutoDutyIpc.IsRunningOurs(), actions, manual, JobLevel(job)) && actions[^1] is { } run)
        {
            actions[^1] = run with
            {
                Start = () =>
                {
                    ran = true;
                    started(duty.Content);
                    return run.Start();
                },
            };
        }

        return (actions, manual);
    }

    private Func<List<StepAction>, List<ManualStep>, bool> MahatmaReady(uint zodiac, Job job) => (actions, manual) =>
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

    private StepAction? BuyMahatmaAction(uint zodiac, List<ManualStep> manual)
    {
        if (catalog.Grind?.Mahatma is not { } shop)
        {
            manual.Add(RelicsStrings.ZodiacBuyMahatma);
            return null;
        }

        if (MissingForTalk() is { } missing)
        {
            manual.Add(NeedsPlugin(RelicsStrings.ZodiacBuyMahatma, missing));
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
                return new TalkTrade(new GameTradeWorld(shop.Npc, shop.Territory), MappingTheRealmIpc.TripClock,
                    IsMenuEntry, weaponName, shown => TextMatches(question.Value, shown), Bought, menuHandler: shop.CustomTalk);
            },
            Bought,
            run => TalkFailureText(run, weaponName));
    }

    private static string LightText(uint novus, uint shield = 0) =>
        Loc.Format(RelicsStrings.ZodiacLight, LightProgress(novus) + (shield == 0 ? 0 : LightProgress(shield)), ZodiacProgress.FullLight * (shield == 0 ? 1 : 2));

    private static string? MahatmaText(uint zodiac) => ZodiacProgress.Mahatma(zodiac) is not { } mahatma ? null
        : mahatma.Complete ? RelicsStrings.ZodiacMahatmaComplete
        : ZodiacProgress.MahatmaValue(zodiac) == 0 ? Loc.Format(RelicsStrings.ZodiacMahatmaNone, mahatma.Mahatma, ZodiacProgress.MahatmaCount)
        : Loc.Format(RelicsStrings.ZodiacMahatma, mahatma.Mahatma, ZodiacProgress.MahatmaCount, mahatma.Resonance, ZodiacProgress.ResonancePerMahatma);

    private static int LightProgress(uint novus) => ZodiacProgress.Light(novus) ?? 0;

    private static int MahatmaProgress(uint zodiac) => ZodiacProgress.MahatmaValue(zodiac) is { } value ? value + 1 : 0;
}
