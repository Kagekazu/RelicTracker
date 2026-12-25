using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace RelicTracker.Framework;

public static class NodeTimes
{
    private const int DayMinutes = 24 * 60;
    private const int Unset = 65535;

    public static (int Start, int Length)[] Of(ExcelModule excel, uint item)
    {
        var nodes = Nodes(excel, item);
        return nodes.Any(windows => windows.Length == 0) ? [] : [.. nodes.SelectMany(windows => windows).Distinct()];
    }

    public static bool NeedsHomeWorld(ExcelModule excel, uint item) => NeedsHomeWorld(Nodes(excel, item));

    // Gather & Chill skips timed nodes on other worlds; an item without a node comes from aetherial reduction, which timed nodes feed.
    public static bool NeedsHomeWorld((int Start, int Length)[][] nodes) => nodes.Length == 0 || nodes.Any(windows => windows.Length > 0);

    private static (int Start, int Length)[][] Nodes(ExcelModule excel, uint item)
    {
        var gathered = excel.GetSheet<GatheringItem>().Where(row => row.Item.RowId == item).Select(row => row.RowId).ToHashSet();
        var bases = excel.GetSheet<GatheringPointBase>().Where(row => row.Item.Any(entry => gathered.Contains(entry.RowId))).Select(row => row.RowId).ToHashSet();
        var hidden = excel.GetSubrowSheet<GatheringItemPoint>().Where(row => gathered.Contains(row.RowId)).SelectMany(row => row).Select(row => row.GatheringPoint.RowId).ToHashSet();
        var transients = excel.GetSheet<GatheringPointTransient>();

        // Unused copies of timed nodes sit in territory 1 without times, which would make the item look always available.
        return
        [
            .. excel.GetSheet<GatheringPoint>()
                .Where(row => (bases.Contains(row.GatheringPointBase.RowId) || hidden.Contains(row.RowId)) && row.TerritoryType.RowId > 1)
                .Select(row => transients.GetRowOrDefault(row.RowId) is { } times ? Windows(times) : []),
        ];
    }

    public static TimeSpan? UntilOpen(IReadOnlyCollection<(int Start, int Length)> windows, double eorzeaMinutes)
    {
        if (windows.Count == 0)
        {
            return null;
        }

        var now = eorzeaMinutes % DayMinutes;
        var wait = windows.Min(window => (now - window.Start + DayMinutes) % DayMinutes < window.Length ? 0 : (window.Start - now + DayMinutes) % DayMinutes);
        return TimeSpan.FromMinutes(wait * 70 / DayMinutes);
    }

    // HHMM; the sheet writes two hours as 160.
    public static int Minutes(int hhmm) => hhmm / 100 * 60 + hhmm % 100;

    private static (int Start, int Length)[] Windows(GatheringPointTransient times)
    {
        if (times.EphemeralStartTime != Unset && times.EphemeralStartTime != times.EphemeralEndTime)
        {
            var start = Minutes(times.EphemeralStartTime);
            return [(start, (Minutes(times.EphemeralEndTime) - start + DayMinutes) % DayMinutes)];
        }

        return times.GatheringRarePopTimeTable.ValueNullable is { RowId: not 0 } table
            ? [.. table.StartTime.Zip(table.Duration).Where(window => window.First != Unset && window.Second != 0).Select(window => (Minutes(window.First), Minutes(window.Second)))]
            : [];
    }
}
