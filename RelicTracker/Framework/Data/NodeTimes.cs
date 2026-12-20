using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace RelicTracker.Framework;

public static class NodeTimes
{
    private const int DayMinutes = 24 * 60;
    private const int Unset = 65535;

    public static (int Start, int Length)[] Of(ExcelModule excel, uint item)
    {
        var gathered = excel.GetSheet<GatheringItem>().Where(row => row.Item.RowId == item).Select(row => row.RowId).ToHashSet();
        var bases = excel.GetSheet<GatheringPointBase>().Where(row => row.Item.Any(entry => gathered.Contains(entry.RowId))).Select(row => row.RowId).ToHashSet();
        var transients = excel.GetSheet<GatheringPointTransient>();

        // Unused copies of timed nodes sit in territory 1 without times, which would make the item look always available.
        var nodes = excel.GetSheet<GatheringPoint>()
            .Where(row => bases.Contains(row.GatheringPointBase.RowId) && row.TerritoryType.RowId > 1)
            .Select(row => transients.GetRowOrDefault(row.RowId) is { } times ? Windows(times) : [])
            .ToArray();
        return nodes.Any(windows => windows.Length == 0) ? [] : [.. nodes.SelectMany(windows => windows).Distinct()];
    }

    // An item without a node of its own comes from aetherial reduction, which is fed by timed nodes.
    public static bool IsTimed(ExcelModule excel, uint item) =>
        !excel.GetSheet<GatheringItem>().Any(row => row.Item.RowId == item) || Of(excel, item).Length > 0;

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
