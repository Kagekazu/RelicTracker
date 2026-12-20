using System.Text.RegularExpressions;
using Dalamud.Game;
using ECommons.ExcelServices;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using RelicTracker.Resources.Names;

namespace RelicTracker.Resources;

// Display text only: matching, saved keys and IPC keep the English names.
internal static partial class GameText
{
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

    public static string Job(Job job)
    {
        var text = Sheet<ClassJob>().GetRowOrDefault((uint)job)?.Abbreviation.ToString();
        return string.IsNullOrEmpty(text) ? job.ToString() : text;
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

    public static string Duty(uint content, string english)
    {
        if (SheetLanguage == ClientLanguage.English)
        {
            return english;
        }

        var text = Sheet<ContentFinderCondition>().GetRowOrDefault(content)?.Name.ToString();
        return string.IsNullOrEmpty(text) ? english : char.ToUpper(text[0], Localization.Current) + text[1..];
    }

    internal static string KeyFor(string english) => NonWord().Replace(english, string.Empty) is var key && key.Length > 0 && char.IsLetter(key[0]) ? key : string.Empty;

    [GeneratedRegex("[^A-Za-z0-9]")]
    private static partial Regex NonWord();
}
