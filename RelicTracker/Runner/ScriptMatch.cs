using System.Globalization;
using System.Text.RegularExpressions;

namespace RelicTracker.Runner;

public static class ScriptMatch
{
    public static bool Same(string expected, string shown) =>
        Plain(expected) is { Length: > 0 } text && string.Equals(text, Plain(shown), StringComparison.OrdinalIgnoreCase);

    public static bool HasNumber(string shown, int number) =>
        Regex.Matches(Regex.Replace(shown, @"(?<=\d)[.,\u00A0\u202F ](?=\d{3})", string.Empty), @"\d+").Any(match => match.Value == number.ToString(CultureInfo.InvariantCulture));

    private static string Plain(string text) =>
        string.Join(' ', text.Replace("\u00AD", string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static bool Matches(IReadOnlyList<(string Text, bool IsText)> pieces, string shown)
    {
        var texts = pieces.Where(piece => piece.IsText && piece.Text.Length > 0).Select(piece => piece.Text).ToList();
        if (texts.Count == 0)
        {
            return false;
        }

        // Some English questions start with a macro and end in just "?", which would fit any question.
        if (!shown.Contains(texts.MaxBy(text => text.Length)!, StringComparison.Ordinal))
        {
            return false;
        }

        var startsWithText = pieces[0].IsText;
        var endsWithText = pieces[^1].IsText;
        if (!startsWithText && !endsWithText)
        {
            return true;
        }

        return (!startsWithText || shown.TrimStart().StartsWith(texts[0], StringComparison.Ordinal))
               && (!endsWithText || shown.TrimEnd().EndsWith(texts[^1], StringComparison.Ordinal));
    }
}
