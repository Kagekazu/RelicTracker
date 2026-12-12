using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Materials;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private StatusMessage? artisanResult;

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

            List<string> steps = [];
            foreach (var step in group.OrderBy(row => row.StepOrder).SelectMany(row => row.ForSteps))
            {
                if (!steps.Contains(step, StringComparer.OrdinalIgnoreCase))
                {
                    steps.Add(step);
                }
            }

            merged.Add(new()
            {
                Step = first.Step,
                StepOrder = group.Min(row => row.StepOrder),
                Material = first.Material,
                DisplayMaterial = first.DisplayMaterial,
                Need = (uint)group.Sum(row => row.Need),
                OwnedInventory = first.OwnedInventory,
                OwnedQuestCredit = (uint)group.Sum(row => row.OwnedQuestCredit),
                Resolved = first.Resolved,
                Purchase = group.Select(row => row.Purchase).FirstOrDefault(purchase => purchase is not null),
                Obtain = first.Obtain,
                ObtainVia = first.ObtainVia,
                BuyAlternative = first.BuyAlternative,
                BuyAlternativeQuest = first.BuyAlternativeQuest,
                OneTime = first.OneTime,
                Craftable = first.Craftable,
                ForSteps = steps,
            });
        }

        return merged;
    }

    private void DrawLucisFirstJobPicker(string expansionId, string? lineFilter)
    {
        if (!ExpansionNames.IsTools(expansionId)
            || (!string.IsNullOrEmpty(lineFilter) && lineFilter != LucisToolShortcut.CollectType)
            || catalog.LinesFor(expansionId).FirstOrDefault(LucisToolShortcut.Applies) is not { } line)
        {
            return;
        }

        var ownership = GetOwnership();
        var jobs = line.JobList;
        var drewLabel = false;
        foreach (var category in LucisToolShortcut.CategoryNames)
        {
            var unfinished = LucisToolShortcut.UnfinishedSlots(line, ownership, category);
            if (unfinished.Count < 2 || LucisToolShortcut.IsCategoryUnlocked(line, ownership, category))
            {
                continue;
            }

            if (!drewLabel)
            {
                ImGui.TextColored(HeaderColor, MaterialsStrings.FirstLucisTool);
                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip(
                        (GatherChillIpc.IsInstalled ? MaterialsStrings.OnlyJobLucisToProviders : MaterialsStrings.OnlyJobLucisToKnightshopper)
                        + Loc.Format(MaterialsStrings.OnceLucisToolSalvagerSellsOthers, LucisToolShortcut.SalvagerGil));
                }

                drewLabel = true;
            }

            var first = LucisToolShortcut.FirstSlot(line, ownership, category, config.LucisFirstJob.GetValueOrDefault(category));
            ImGui.SameLine();
            ImGui.TextUnformatted(category == "crafter" ? MaterialsStrings.Crafter : MaterialsStrings.Gatherer);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(80);
            if (ImGui.BeginCombo($"##lucis_first_{category}", first >= 0 && first < jobs.Count ? GameText.Job(jobs[first]) : "-"))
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

                ImGui.EndCombo();
            }
        }
    }

    private List<ShoppingQuestRewardRow> GetPrefarmRewards(string expansionId, IReadOnlyList<RelicLineStatus> statuses, Func<uint, uint> ownedLookup)
    {
        if (!data.Expansions.TryGetValue(expansionId, out var sheet))
        {
            return [];
        }

        var questRewards = ShoppingListBuilder.BuildQuestRewardIndex(sheet);
        var ownership = GetOwnership();
        var isTools = ExpansionNames.IsTools(expansionId);
        List<ShoppingQuestRewardRow> rewards = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (status, tiers, skipped) in UnfinishedSteps(statuses, ownership))
        {
            foreach (var tier in tiers)
            {
                foreach (var reward in ShoppingListBuilder.GetQuestRewards(status.Line.StepName(tier), questRewards, ownedLookup))
                {
                    // On tool lines a reward belongs to specific jobs (a Talan seal per gatherer); keep it
                    // only while one of those jobs still needs the step and isn't buying its Lucis tool.
                    if (isTools
                        && questRewards.ProductJobs.TryGetValue(reward.Material, out var jobs)
                        && !Enumerable.Range(0, status.Line.Jobs).Any(slot =>
                            ShoppingListBuilder.ToolMaterialAppliesToSlot(jobs, slot, stepHasFisherSection: true)
                            && !skipped.Contains(slot)
                            && !ownership.IsStepDoneOrManual(status.Line, slot, tier)))
                    {
                        continue;
                    }

                    if (seen.Add(reward.Material))
                    {
                        rewards.Add(reward);
                    }
                }
            }
        }

        return rewards;
    }

    private IEnumerable<(RelicLineStatus Status, List<int> Tiers, HashSet<int> Skipped)> UnfinishedSteps(
        IReadOnlyList<RelicLineStatus> statuses,
        RelicOwnership ownership)
    {
        foreach (var status in statuses.OrderBy(status => status.Line.TypeOrder))
        {
            List<int> tiers = [.. Enumerable.Range(0, status.TierCount).Where(tier => status.Line.Jobs - status.ReachedPerStep[tier] > 0)];
            if (tiers.Count > 0)
            {
                yield return (status, tiers, LucisToolShortcut.SkippedSlots(status.Line, ownership, config.LucisFirstJob));
            }
        }
    }
}
