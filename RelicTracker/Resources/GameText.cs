using System.Text.RegularExpressions;
using Dalamud.Game;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using RelicTracker.Resources.Names;

namespace RelicTracker.Resources;

// Display text only: matching, saved keys and IPC keep the English names.
internal static partial class GameText
{
    private static Dictionary<string, uint>? _jobRows;
    private static Dictionary<string, uint>? _dutyRows;

    // Global clients ship en/ja/de/fr sheets; other languages use the client's own.
    private static ClientLanguage? SheetLanguage => Localization.Current.TwoLetterISOLanguageName switch
    {
        "en" => ClientLanguage.English,
        "ja" => ClientLanguage.Japanese,
        "de" => ClientLanguage.German,
        "fr" => ClientLanguage.French,
        _ => null,
    };

    public static ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T>
    {
        try
        {
            return Svc.Data.GetExcelSheet<T>(SheetLanguage);
        }
        catch (Exception)
        {
            return Svc.Data.GetExcelSheet<T>();
        }
    }

    public static string Name(string? english)
    {
        if (string.IsNullOrEmpty(english))
        {
            return english ?? string.Empty;
        }

        var key = KeyFor(english);
        return key.Length == 0 ? english : NamesStrings.ResourceManager.GetString(key, Localization.Current) ?? english;
    }

    public static string Job(string? englishAbbreviation)
    {
        if (string.IsNullOrEmpty(englishAbbreviation))
        {
            return englishAbbreviation ?? string.Empty;
        }

        _jobRows ??= GameSheets.English<ClassJob>()
            .Where(row => !row.Abbreviation.IsEmpty)
            .GroupBy(row => row.Abbreviation.ToString(), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().RowId, StringComparer.Ordinal);
        if (!_jobRows.TryGetValue(englishAbbreviation, out var rowId))
        {
            return englishAbbreviation;
        }

        var text = Sheet<ClassJob>().GetRowOrDefault(rowId)?.Abbreviation.ToString();
        return string.IsNullOrEmpty(text) ? englishAbbreviation : text;
    }

    public static string Expansion(string expansionId)
    {
        uint? row = expansionId switch
        {
            "ARR" => 0,
            "HW" => 1,
            "SB" => 2,
            "ShB" => 3,
            "EW" => 4,
            "DT" => 5,
            _ => null,
        };
        var text = row is { } id ? Sheet<ExVersion>().GetRowOrDefault(id)?.Name.ToString() : null;
        return string.IsNullOrEmpty(text) ? Name(ExpansionNames.LongName(expansionId)) : text;
    }

    public static string Duty(string englishName)
    {
        _dutyRows ??= BuildDutyRows();
        if (!_dutyRows.TryGetValue(englishName, out var rowId))
        {
            return englishName;
        }

        if (SheetLanguage == ClientLanguage.English)
        {
            return englishName;
        }

        var text = Sheet<ContentFinderCondition>().GetRowOrDefault(rowId)?.Name.ToString();
        return string.IsNullOrEmpty(text) ? englishName : char.ToUpper(text[0], Localization.Current) + text[1..];
    }

    // The sheet says "the Unending Coil of Bahamut (Ultimate)"; the bundled data says "The Unending Coil of Bahamut".
    private static Dictionary<string, uint> BuildDutyRows()
    {
        Dictionary<string, uint> rows = new(StringComparer.OrdinalIgnoreCase);
        foreach (var row in GameSheets.English<ContentFinderCondition>())
        {
            var name = row.Name.ToString();
            if (name.EndsWith(" (Ultimate)", StringComparison.Ordinal))
            {
                rows.TryAdd(name[..^" (Ultimate)".Length], row.RowId);
            }
        }

        return rows;
    }

    internal static string KeyFor(string english) => NonWord().Replace(english, string.Empty) is var key && key.Length > 0 && char.IsLetter(key[0]) ? key : string.Empty;

    [GeneratedRegex("[^A-Za-z0-9]")]
    private static partial Regex NonWord();
}
