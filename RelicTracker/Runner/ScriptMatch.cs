namespace RelicTracker.Runner;

public static class ScriptMatch
{
    public static bool Same(string expected, string shown) =>
        Plain(expected) is { Length: > 0 } text && string.Equals(text, Plain(shown), StringComparison.OrdinalIgnoreCase);

    private static string Plain(string text) =>
        string.Join(' ', text.Replace("\u00AD", string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static bool Matches(IReadOnlyList<(string Text, bool IsText)> pieces, string shown)
    {
        var texts = pieces.Where(piece => piece.IsText && piece.Text.Length > 0).Select(piece => piece.Text).ToList();
        if (texts.Count == 0)
        {
            return false;
        }

        // Only the outer text is checked: inner pieces (" and ") can depend on macros, e.g. one weapon or two.
        var startsWithText = pieces[0].IsText;
        var endsWithText = pieces[^1].IsText;
        if (!startsWithText && !endsWithText)
        {
            return shown.Contains(texts[0], StringComparison.Ordinal);
        }

        return (!startsWithText || shown.TrimStart().StartsWith(texts[0], StringComparison.Ordinal))
               && (!endsWithText || shown.TrimEnd().EndsWith(texts[^1], StringComparison.Ordinal));
    }
}
