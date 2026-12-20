using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const uint WhereforeArtThou = 356;

    private static byte ZodiacSequence(uint quest) => (byte)QuestSequence(quest);

    private bool DoesZodiacQuests => config.ZodiacWithBooks && IsQuestDone(WhereforeArtThou + 65536u) && QuestionableIpc.IsReady;

    private void PlanZodiacQuest(uint dungeon, IReadOnlySet<uint> runBefore, List<StepAction> actions, HashSet<uint> unpaid)
    {
        if (!DoesZodiacQuests || ZodiacOverlap.StopFor(dungeon, ZodiacSequence, runBefore) is not var (quest, sequence) || unpaid.Contains(quest.Id)
            || GetOnCharacterItemCount(quest.Reward) > 0 || !QuestionableIpc.HasPath(quest.Id) || !QuestionableIpc.CanStart(quest.Id))
        {
            return;
        }

        if (BuyFirstItems(quest) is not { } buys)
        {
            unpaid.Add(quest.Id);
            RunnerLog($"Zodiac quest {quest.Id} left for later: its first items can't be bought yet");
            return;
        }

        actions.AddRange(buys);
        actions.Add(QuestAction(quest.Id, RelicsStrings.RunnerDoQuest, () => ZodiacSequence(quest.Id) >= sequence, true));
    }

    private unsafe List<StepAction>? BuyFirstItems(ZodiacOverlap.Quest quest)
    {
        bool Needs(uint item) => ZodiacOverlap.NeedsFirstItem((int)GetOnCharacterItemCount(item), ZodiacSequence(quest.Id));
        List<StepAction> buys = [];
        foreach (var item in quest.FirstItems.Where(Needs))
        {
            var row = data.Expansions["ARR"].Materials.FirstOrDefault(row => row is { Step: "Zodiac", Obtain: "buy" } && row.MaterialIds.Contains(item));
            if (row is null || !KnightshopperIpc.IsReady || !KnightshopperIpc.TryParseCurrency(row.ObtainVia, out var currency))
            {
                return null;
            }

            var inventory = InventoryManager.Instance();
            var affordable = currency switch
            {
                KnightshopperCurrency.Gil => inventory->GetGil() >= ZodiacItemGil,
                KnightshopperCurrency.Tomestone => PoeticsHeld() >= PoeticsPerBook + (TomestonePriceOf(item)?.Cost ?? uint.MaxValue - PoeticsPerBook),
                _ => inventory->GetCompanySeals(PlayerState.Instance()->GrandCompany) >= BombardCoreSeals,
            };
            if (!affordable)
            {
                return null;
            }

            buys.Add(KnightshopperAction(Loc.Format(RelicsStrings.RunnerBuy, ItemDisplayNames.Resolve(item), KnightshopperIpc.CurrencyLabel(currency)), currency,
                () => [(item, 1)], () => !Needs(item)));
        }

        return buys;
    }

    private const uint ZodiacItemGil = 100_000;
    private const uint BombardCoreSeals = 20_000;
}
