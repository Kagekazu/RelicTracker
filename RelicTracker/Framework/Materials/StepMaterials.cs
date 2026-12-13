namespace RelicTracker.Framework;

public readonly record struct MaterialCount(uint Need, uint Inventory, uint Credit)
{
    public uint Left => Need > Inventory + Credit ? Need - Inventory - Credit : 0;
}

public sealed record StepMaterial(ExpansionMaterialRow Row, string Name, MaterialCount Count, int Depth)
{
    public bool IsCraftProduct => Depth == 0 && StepMaterials.HasRole(Row, "craft");

    public bool IsPrecraft => Depth == 1 && StepMaterials.HasRole(Row, "precraft");

    public bool IsScrip => Depth == 1 && StepMaterials.HasRole(Row, "scrip");
}

// What one job still needs for a step: each turn-in craft, what it is made from, then everything else.
public static class StepMaterials
{
    public static List<StepMaterial> Build(
        ExpansionSheet sheet, string step, bool isTools, int slot, Func<ExpansionMaterialRow, bool> skip, Func<ExpansionMaterialRow, uint, MaterialCount> count)
    {
        var hasFisherSection = isTools && ShoppingListBuilder.ToolStepHasFisherSection(sheet, step);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        List<(ExpansionMaterialRow Row, string Name)> rows = [];
        foreach (var row in sheet.Materials)
        {
            if (string.IsNullOrWhiteSpace(row.Material)
                || !string.Equals(row.Step?.Trim(), step, StringComparison.OrdinalIgnoreCase)
                || ShoppingListBuilder.IsQuestRewardRow(row)
                || !AppliesTo(row))
            {
                continue;
            }

            var name = row.Material.Trim();
            if (seen.Add($"{name}|{row.CraftOf}") && row.PerUnitCount > 0 && !skip(row))
            {
                rows.Add((row, name));
            }
        }

        List<StepMaterial> result = [];
        foreach (var (row, name) in rows.Where(entry => HasRole(entry.Row, "craft")))
        {
            AddParts(name, row.PerUnitCount, Add(row, name, row.PerUnitCount, 0), 1);
        }

        foreach (var (row, name) in rows.Where(entry => !HasRole(entry.Row, "craft") && string.IsNullOrWhiteSpace(entry.Row.CraftOf)))
        {
            Add(row, name, row.PerUnitCount, 0);
        }

        return result;

        // Tool rows flag the job slots; weapon rows apply to every job unless they're job-specific.
        bool AppliesTo(ExpansionMaterialRow row) => isTools
            ? ShoppingListBuilder.ToolMaterialAppliesToSlot(row.Jobs, slot, hasFisherSection)
            : !ShoppingListBuilder.IsJobSpecific(row.Jobs) || (slot < row.Jobs.Count && row.Jobs[slot] == true);

        // Ingredients only for what is still to be made; those bought or gathered whole come before the ones crafted first.
        void AddParts(string product, uint made, uint left, int depth)
        {
            if (left == 0)
            {
                return;
            }

            var parts = rows.Where(entry => string.Equals(entry.Row.CraftOf?.Trim(), product, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var (row, name) in parts.Where(entry => depth > 1 || !HasRole(entry.Row, "precraft")))
            {
                Add(row, name, Share(row), depth);
            }

            foreach (var (row, name) in parts.Where(entry => depth == 1 && HasRole(entry.Row, "precraft")))
            {
                AddParts(name, row.PerUnitCount, Add(row, name, Share(row), depth), depth + 1);
            }

            uint Share(ExpansionMaterialRow row) => (uint)((((ulong)row.PerUnitCount * left) + made - 1) / made);
        }

        // Two crafts can use the same material; it is one row, because both draw on the same bags.
        uint Add(ExpansionMaterialRow row, string name, uint need, int depth)
        {
            var index = depth == 0 ? -1 : result.FindIndex(entry => entry.Depth > 0 && string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                var total = count(row, result[index].Count.Need + need);
                result[index] = result[index] with { Count = total };
                return Math.Min(need, total.Left);
            }

            var counted = count(row, need);
            result.Add(new(row, name, counted, depth));
            return row.MaterialIds.Count > 0 ? counted.Left : need;
        }
    }

    internal static bool HasRole(ExpansionMaterialRow row, string role) => string.Equals(row.Role, role, StringComparison.OrdinalIgnoreCase);
}
