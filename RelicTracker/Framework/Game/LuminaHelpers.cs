using ECommons.ExcelServices;
using Dalamud.Game;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace RelicTracker.Framework;

internal static class GameSheets
{
    public static ExcelSheet<T> English<T>() where T : struct, IExcelRow<T>
    {
        try
        {
            return Svc.Data.GetExcelSheet<T>(ClientLanguage.English);
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[RelicTracker] English {Sheet} sheet unavailable; falling back to client language.", typeof(T).Name);
            return Svc.Data.GetExcelSheet<T>();
        }
    }
}

internal static class ItemDisplayNames
{
    // Display only; matching uses the English sheets.
    public static string Label(IReadOnlyList<uint> itemIds, string bundledName)
    {
        if (itemIds.Count != 1)
        {
            return bundledName;
        }

        return Resolve(itemIds[0], bundledName);
    }

    public static string Resolve(uint itemId, string fallback = "")
    {
        if (itemId == 0)
        {
            return fallback;
        }

        var item = Resources.GameText.Sheet<Item>().GetRowOrDefault(itemId);
        if (item is null)
        {
            return fallback;
        }

        var name = item.Value.Name.ToString().Trim();
        return string.IsNullOrEmpty(name) ? fallback : name;
    }
}

internal static class BundledData
{
    public static string DirectoryPath =>
        Path.Combine(Svc.PluginInterface.AssemblyLocation.DirectoryName ?? ".", "Data");

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static T? ReadJson<T>(string fileName)
    {
        var path = Path.Combine(DirectoryPath, fileName);
        if (!File.Exists(path))
        {
            Svc.Log.Warning("[RelicTracker] Missing data file: {Path}", path);
            return default;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions);
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "[RelicTracker] Failed to read {Path}", path);
            return default;
        }
    }
}

internal static class EnglishJobs
{
    public static string? Current =>
        GameSheets.English<ClassJob>().GetRowOrDefault(Svc.PlayerState.ClassJob.RowId)?.Abbreviation.ToString();

    public static string[] ForItem(uint itemId) =>
        Svc.Data.GetExcelSheet<Item>().GetRowOrDefault(itemId)?.ClassJobCategory.ValueNullable is { } category
            ? [.. Enum.GetValues<Job>().Where(job => job != Job.ADV && category.IsJobInCategory(job)).Select(job => job.ToString())]
            : [];
}
