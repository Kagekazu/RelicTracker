namespace RelicTracker.Framework;

public readonly record struct MaterialCount(uint Need, uint Inventory, uint Credit)
{
    public uint Left => Need > Inventory + Credit ? Need - Inventory - Credit : 0;
}

public sealed record StepMaterial(ExpansionMaterialRow Row, MaterialCount Count, int Depth)
{
    public string Name => Row.Material?.Trim() ?? string.Empty;

    public bool IsCraftProduct => Depth == 0 && StepMaterials.HasRole(Row, "craft");

    public bool IsPrecraft => Depth == 1 && StepMaterials.HasRole(Row, "precraft");

    public bool IsScrip => Depth == 1 && StepMaterials.HasRole(Row, "scrip");
}

public static class StepMaterials
{
    public static List<StepMaterial> Build(
        ExpansionSheet sheet, string step, bool isTools, int slot, Func<ExpansionMaterialRow, bool> skip, Func<ExpansionMaterialRow, uint, MaterialCount> count)
    {
        var hasFisherSection = isTools && ShoppingListBuilder.ToolStepHasFisherSection(sheet, step);
        HashSet<(uint Item, uint CraftOf)> seen = [];
        List<ExpansionMaterialRow> rows = [];
        foreach (var row in sheet.Materials)
        {
            if (!string.Equals(row.Step?.Trim(), step, StringComparison.OrdinalIgnoreCase)
                || ShoppingListBuilder.IsQuestRewardRow(row)
                || !AppliesTo(row))
            {
                continue;
            }

            if (seen.Add((row.ItemId, row.CraftOfId)) && row.PerUnit > 0 && !skip(row))
            {
                rows.Add(row);
            }
        }

        List<StepMaterial> result = [];
        foreach (var row in rows.Where(row => HasRole(row, "craft")))
        {
            AddParts(row.ItemId, row.PerUnit, Add(row, row.PerUnit, 0), 1);
        }

        foreach (var row in rows.Where(row => !HasRole(row, "craft") && row.CraftOfId == 0))
        {
            Add(row, row.PerUnit, 0);
        }

        return result;

        bool AppliesTo(ExpansionMaterialRow row) => isTools
            ? ShoppingListBuilder.ToolMaterialAppliesToSlot(row.Jobs, slot, hasFisherSection)
            : !ShoppingListBuilder.IsJobSpecific(row.Jobs) || (slot < row.Jobs.Count && row.Jobs[slot] == true);

        void AddParts(uint product, uint made, uint left, int depth)
        {
            if (left == 0)
            {
                return;
            }

            var parts = rows.Where(row => row.CraftOfId == product).ToList();
            foreach (var row in parts.Where(row => depth > 1 || !HasRole(row, "precraft")))
            {
                Add(row, Share(row), depth);
            }

            foreach (var row in parts.Where(row => depth == 1 && HasRole(row, "precraft")))
            {
                AddParts(row.ItemId, row.PerUnit, Add(row, Share(row), depth), depth + 1);
            }

            uint Share(ExpansionMaterialRow row) => (uint)((((ulong)row.PerUnit * left) + made - 1) / made);
        }

        uint Add(ExpansionMaterialRow row, uint need, int depth)
        {
            var index = depth == 0 ? -1 : result.FindIndex(entry => entry.Depth > 0 && entry.Row.ItemId == row.ItemId);
            if (index >= 0)
            {
                var total = count(row, result[index].Count.Need + need);
                result[index] = result[index] with { Count = total };
                return Math.Min(need, total.Left);
            }

            var counted = count(row, need);
            result.Add(new(row, counted, depth));
            return row.MaterialIds.Count > 0 ? counted.Left : need;
        }
    }

    internal static bool HasRole(ExpansionMaterialRow row, string role) => string.Equals(row.Role, role, StringComparison.OrdinalIgnoreCase);
}
