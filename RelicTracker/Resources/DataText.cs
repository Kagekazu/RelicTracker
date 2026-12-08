using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;

namespace RelicTracker.Resources;

// Translated note files sit next to the English ones as <file>.<culture>.json with the same keys.
internal static class DataText
{
    private static readonly Dictionary<string, JsonNode?> Files = new(StringComparer.Ordinal);

    [return: NotNullIfNotNull(nameof(english))]
    public static string? Get(string file, string? english, params string[] path)
    {
        var culture = Localization.Current.Name;
        if (string.IsNullOrEmpty(english) || culture == "en")
        {
            return english;
        }

        var node = Load($"{file}.{culture}.json");
        foreach (var key in path)
        {
            node = node is JsonObject obj && obj.TryGetPropertyValue(key, out var child) ? child : null;
        }

        return node is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text)
            ? text
            : english;
    }

    private static JsonNode? Load(string fileName)
    {
        if (Files.TryGetValue(fileName, out var cached))
        {
            return cached;
        }

        JsonNode? root = null;
        var path = Path.Combine(BundledData.DirectoryPath, fileName);
        if (File.Exists(path))
        {
            try
            {
                root = JsonNode.Parse(File.ReadAllText(path));
            }
            catch (Exception ex)
            {
                Svc.Log.Error(ex, "[RelicTracker] Failed to read {Path}", path);
            }
        }

        Files[fileName] = root;
        return root;
    }
}
