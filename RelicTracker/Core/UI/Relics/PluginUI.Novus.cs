using Lumina.Excel.Sheets;
using RelicTracker.Framework;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Scrolls;

namespace RelicTracker;

// Novus: Hubairtin makes the Sphere Scroll from ink, and materia is infused into it through the scroll's own window.
public sealed partial class PluginUI
{
    private const uint Hubairtin = 1009151;
    private const uint CentralThanalan = 141;
    private const uint ScrollTalk = 721067;
    private const string ScrollScript = "custom/001/CmnDefRelicWeapon030GetReplica_00171";
    private const uint ObtainScrollRow = 1; // "Obtain a sphere scroll."; the entry after it removes infusions
    private const uint ScrollQuestionRow = 11;
    private const uint InfusionRiskRow = 2489; // "If the infusion fails you will lose the materia but not the alexandrite. Proceed?"

    private static int HeldCount(uint item) => (int)GetOnCharacterItemCount(item);

    private static int[] InfusedInto(SphereScroll scroll) => ZodiacProgress.ScrollStats(scroll.Item) ?? new int[scroll.Stats.Count];

    private static bool IsFull(SphereScroll scroll) => InfusedInto(scroll).Sum() >= scroll.Limit;

    private int[]? ScrollTargets(SphereScroll scroll) => ScrollPlan.Targets(
        scroll.Stats, InfusedInto(scroll), scroll.Limit, stat => config.NovusStats.Count == 0 || config.NovusStats.Contains(stat), HeldCount);

    // Whether the turn-in can follow: every scroll is in the bags and the materia to fill it should be enough.
    private bool PlanScrolls(RelicLine line, int slot, List<StepAction> turnIn, List<string> manual)
    {
        List<SphereScroll> scrolls = [.. NovusOf(line, slot).Select(novus => SphereScrolls.Of(Svc.Data.Excel, novus)).OfType<SphereScroll>()];
        if (scrolls.All(IsFull))
        {
            return true;
        }

        foreach (var scroll in scrolls.Where(scroll => ZodiacProgress.ScrollStats(scroll.Item) is null))
        {
            if (GetScrollAction(scroll.Item, manual) is not { } get)
            {
                return false;
            }

            turnIn.Add(get);
        }

        if (scrolls.Any(scroll => ScrollTargets(scroll) is null))
        {
            manual.Add(RelicsStrings.NovusStatsTooFew);
            return false;
        }

        var missing = MissingMateria(scrolls);
        turnIn.Add(InfuseAction(scrolls, missing.Count > 0));
        if (missing.Count > 0)
        {
            manual.Add(MissingMateriaText(missing));
        }

        return missing.Count == 0;
    }

    private StepAction? GetScrollAction(uint scroll, List<string> manual)
    {
        var name = ItemDisplayNames.Resolve(scroll);
        var what = Loc.Format(RelicsStrings.RunnerTradeFor, name);
        if (MissingForTalk() is { } plugin)
        {
            manual.Add(Loc.Format(RelicsStrings.RunnerNeedsPlugin, what, plugin));
            return null;
        }

        var talk = SheetText<CustomTalk>(ScrollTalk, row => row.MainOption);
        if (talk.Length == 0 || ScriptRow(ScrollScript, ObtainScrollRow) is not { } obtain || ScriptRow(ScrollScript, ScrollQuestionRow) is not { } question)
        {
            manual.Add(what);
            return null;
        }

        bool Received() => ZodiacProgress.ScrollStats(scroll) is not null;
        return RunAction(
            what,
            () => new TalkTrade(new GameTradeWorld(Hubairtin, CentralThanalan, skipTalk: true), () => Environment.TickCount64,
                entry => string.Equals(entry, talk, StringComparison.OrdinalIgnoreCase) || TextMatches(obtain, entry),
                SheetText<Item>(scroll, row => row.Name), shown => TextMatches(question, shown), Received),
            Received,
            run => TalkFailureText(run, name));
    }

    private StepAction InfuseAction(IReadOnlyList<SphereScroll> scrolls, bool partly)
    {
        ScrollStep? Next()
        {
            if (HeldCount(Alexandrite) == 0)
            {
                return null;
            }

            foreach (var scroll in scrolls.Where(scroll => !IsFull(scroll)))
            {
                if (ScrollTargets(scroll) is { } targets && ScrollPlan.Next(scroll.Stats, InfusedInto(scroll), targets, HeldCount) is var (materia, entry))
                {
                    return new(scroll.Item, materia, entry);
                }
            }

            return null;
        }

        bool IsRisk(string question) => GameText.Sheet<Addon>().GetRowOrDefault(InfusionRiskRow)?.Text is { } risk && TextMatches(risk, question);
        return RunAction(
            Loc.Format(RelicsStrings.RunnerInfuseScroll, string.Join(", ", scrolls.Select(scroll => ItemDisplayNames.Resolve(scroll.Item)))),
            () => new ScrollInfusion(new GameScrollWorld(IsRisk, HeldCount), () => Environment.TickCount64, Next, RunnerLog),
            () => scrolls.All(IsFull) || (partly && Next() is null),
            run => InfusionFailureText(run, scrolls),
            _ => string.Join("\n", scrolls.Select(scroll => $"{ItemDisplayNames.Resolve(scroll.Item)}: {InfusedInto(scroll).Sum():N0} / {scroll.Limit:N0}")));
    }

    private string InfusionFailureText(ScrollInfusion run, IReadOnlyList<SphereScroll> scrolls) => run.Failure switch
    {
        InfusionFailure.Question => Loc.Format(RelicsStrings.TradeGameAsked, run.Detail ?? string.Empty),
        InfusionFailure.None when HeldCount(Alexandrite) == 0 => Loc.Format(RelicsStrings.RunnerManualGet, ItemDisplayNames.Resolve(Alexandrite)),
        InfusionFailure.None when MissingMateria(scrolls) is { Count: > 0 } missing => MissingMateriaText(missing),
        _ => RelicsStrings.NovusInfusionStopped,
    };

    private Dictionary<uint, int> MissingMateria(IReadOnlyList<SphereScroll> scrolls)
    {
        Dictionary<uint, int> missing = [];
        foreach (var (materia, need) in scrolls.Where(scroll => !IsFull(scroll))
                     .SelectMany(scroll => ScrollTargets(scroll) is { } targets ? ScrollPlan.Needs(scroll.Stats, InfusedInto(scroll), targets) : [])
                     .GroupBy(entry => entry.Key, (materia, entries) => (materia, entries.Sum(entry => entry.Value))))
        {
            if (need > HeldCount(materia))
            {
                missing[materia] = need - HeldCount(materia);
            }
        }

        return missing;
    }

    private static string MissingMateriaText(Dictionary<uint, int> missing) => Loc.Format(
        RelicsStrings.NovusMateriaMissing, string.Join(", ", missing.OrderBy(entry => entry.Key).Select(entry => $"{entry.Value:N0} × {ItemDisplayNames.Resolve(entry.Key)}")));

    private static string StatName(uint stat) => GameText.Sheet<BaseParam>().GetRowOrDefault(stat)?.Name.ExtractText() ?? string.Empty;

    // The stats are the same for every scroll.
    private static IEnumerable<uint> NovusStatChoices() =>
        Svc.Data.GetExcelSheet<Relic3Materia>().Where(row => row.RowId != 0).Select(row => Svc.Data.GetExcelSheet<Materia>().GetRow(row.Unknown0).BaseParam.RowId);
}
