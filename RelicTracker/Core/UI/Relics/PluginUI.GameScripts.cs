using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    // The yes/no the script asks, in the client language; its item names are macros, so match the text around them.
    private static Func<string, bool>? ScriptQuestion(string script, string suffix, string weaponName)
    {
        if (ScriptLine(script, suffix) is not { } text || text.ExtractText().Contains('★'))
        {
            return null;
        }

        // Eureka's yes/no doesn't name the weapon; Jalzahn's does.
        var namesWeapon = text.Any(payload => payload.Type != Lumina.Text.ReadOnly.ReadOnlySePayloadType.Text);
        return question => (!namesWeapon || question.Contains(weaponName, StringComparison.OrdinalIgnoreCase)) && TextMatches(text, question);
    }

    // A script menu entry in the client language; NotOptions are plain lines that would also match (the DoW/DoM variants).
    private static Func<string, bool> ScriptOption(ScriptMenu menu)
    {
        var option = ScriptLine(menu.Script, menu.Option);
        var excluded = menu.NotOptions.Select(key => ScriptLine(menu.Script, key)?.ExtractText().Trim()).OfType<string>().ToList();
        return entry => option is { } text && !excluded.Contains(entry, StringComparer.Ordinal) && TextMatches(text, entry);
    }

    private static Lumina.Text.ReadOnly.ReadOnlySeString? ScriptLine(string script, string suffix)
    {
        var key = $"TEXT_{script[(script.LastIndexOf('/') + 1)..].ToUpperInvariant()}_{suffix}";
        try
        {
            foreach (var row in Svc.Data.GetExcelSheet<ScriptText>(name: script))
            {
                if (row.Key.ExtractText() == key)
                {
                    return row.Value;
                }
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Could not read {Script}.", script);
        }

        return null;
    }

    private static Lumina.Text.ReadOnly.ReadOnlySeString? ScriptRow(string script, uint row)
    {
        try
        {
            return Svc.Data.GetExcelSheet<ScriptText>(name: script).GetRowOrDefault(row)?.Value;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Could not read {Script}.", script);
            return null;
        }
    }

    // Compares on-screen text with a sheet string whose macros (item names, numbers) are filled in by the game.
    private static bool TextMatches(Lumina.Text.ReadOnly.ReadOnlySeString template, string shown)
    {
        List<(string Text, bool IsText)> pieces = [];
        foreach (var payload in template)
        {
            var isText = payload.Type == Lumina.Text.ReadOnly.ReadOnlySePayloadType.Text;
            pieces.Add((isText ? System.Text.Encoding.UTF8.GetString(payload.Body.Span).Trim() : string.Empty, isText));
        }

        return pieces.Count > 0 && ScriptMatch.Matches(pieces, shown);
    }
}
