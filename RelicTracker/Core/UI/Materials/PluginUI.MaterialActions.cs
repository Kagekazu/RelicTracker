using Genesis;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Materials;

namespace RelicTracker;

public sealed partial class PluginUI
{
    // Inventory is counted once per material, not summed per row.
    private static List<ShoppingMaterialRow> MergeByMaterial(IReadOnlyList<ShoppingMaterialRow> rows)
    {
        List<ShoppingMaterialRow> merged = [];
        foreach (var group in rows
            .GroupBy(row => (row.Material.ToLowerInvariant(), row.OneTime))
            .OrderBy(group => group.Min(row => row.StepOrder)))
        {
            var first = group.First();
            if (!group.Skip(1).Any())
            {
                merged.Add(first);
                continue;
            }

            merged.Add(first with
            {
                StepOrder = group.Min(row => row.StepOrder),
                Need = (uint)group.Sum(row => row.Need),
                OwnedQuestCredit = (uint)group.Sum(row => row.OwnedQuestCredit),
                Purchase = group.Select(row => row.Purchase).FirstOrDefault(purchase => purchase is not null),
                ForSteps = [.. group.OrderBy(row => row.StepOrder).SelectMany(row => row.ForSteps).Distinct(StringComparer.OrdinalIgnoreCase)],
            });
        }

        return merged;
    }

    private void DrawLucisFirstJobPicker(RelicLine line)
    {
        if (!LucisToolShortcut.Applies(line))
        {
            return;
        }

        var ownership = GetOwnership();
        var jobs = line.JobList;
        var categories = LucisToolShortcut.CategoryNames
            .Select(category => (Category: category, Unfinished: LucisToolShortcut.UnfinishedSlots(line, ownership, category)))
            .Where(entry => entry.Unfinished.Count >= 2 && !LucisToolShortcut.IsCategoryUnlocked(line, ownership, entry.Category))
            .ToArray();
        if (categories.Length == 0)
        {
            return;
        }

        var help = (GatherChillIpc.IsInstalled ? MaterialsStrings.OnlyJobLucisToProviders : MaterialsStrings.OnlyJobLucisToKnightshopper)
            + Loc.Format(MaterialsStrings.OnceLucisToolSalvagerSellsOthers, LucisToolShortcut.SalvagerGil);
        using var card = Widgets.Card(MaterialsStrings.FirstLucisTool);
        foreach (var (category, unfinished) in categories)
        {
            var first = LucisToolShortcut.FirstSlot(line, ownership, category, config.LucisFirstJob.GetValueOrDefault(category));
            Widgets.ComboRow(category == "crafter" ? MaterialsStrings.Crafter : MaterialsStrings.Gatherer,
                first >= 0 && first < jobs.Count ? GameText.Job(jobs[first]) : "-",
                () =>
                {
                    foreach (var slot in unfinished.Where(slot => slot < jobs.Count))
                    {
                        if (ImGui.Selectable(GameText.Job(jobs[slot]) + "##" + jobs[slot], slot == first))
                        {
                            config.LucisFirstJob[category] = jobs[slot];
                            config.OnSettingChanged();
                            InvalidateShoppingCache();
                        }
                    }
                }, help);
        }
    }

    private List<ShoppingQuestRewardRow> GetPrefarmRewards(RelicLineStatus status, Func<uint, uint> ownedLookup)
    {
        var line = status.Line;
        if (!data.Expansions.TryGetValue(line.Expansion, out var sheet))
        {
            return [];
        }

        var questRewards = ShoppingListBuilder.BuildQuestRewardIndex(sheet);
        var ownership = GetOwnership();
        var isTools = ExpansionNames.IsTools(line.Expansion);
        var skipped = LucisToolShortcut.SkippedSlots(line, ownership, config.LucisFirstJob);
        List<ShoppingQuestRewardRow> rewards = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (var tier in UnfinishedTiers(status))
        {
            foreach (var reward in ShoppingListBuilder.GetQuestRewards(line.StepName(tier), questRewards, ownedLookup))
            {
                // On tool lines a reward belongs to specific jobs (a Talan seal per gatherer); keep it
                // only while one of those jobs still needs the step and isn't buying its Lucis tool.
                if (isTools
                    && questRewards.ProductJobs.TryGetValue(reward.Material, out var jobs)
                    && !Enumerable.Range(0, line.Jobs).Any(slot =>
                        ShoppingListBuilder.ToolMaterialAppliesToSlot(jobs, slot, stepHasFisherSection: true)
                        && !skipped.Contains(slot)
                        && !ownership.IsStepDoneOrManual(line, slot, tier)))
                {
                    continue;
                }

                if (seen.Add(reward.Material))
                {
                    rewards.Add(reward);
                }
            }
        }

        return rewards;
    }

    private static IEnumerable<int> UnfinishedTiers(RelicLineStatus status) =>
        Enumerable.Range(0, status.TierCount).Where(tier => status.Line.Jobs > status.ReachedPerStep[tier]);
}
