namespace RelicTracker;

public static class LegacyConfigMigration
{
    private const string OldAssembly = "RelicTracker";
    private const string NewAssembly = "Reliquary";

    public static void Run(FileInfo configFile)
    {
        var oldFile = Path.Combine(configFile.DirectoryName ?? ".", $"{OldAssembly}.json");
        if (configFile.Exists || !File.Exists(oldFile))
        {
            return;
        }

        // A failure ends the load on purpose: starting empty would save a new file, and the copy would never be tried again.
        var temp = configFile.FullName + ".tmp";
        File.WriteAllText(temp, RewriteAssemblyName(ReadWhenFree(oldFile)));
        File.Move(temp, configFile.FullName);
        Svc.Log.Information("[Reliquary] Copied saved progress from RelicTracker.");
    }

    private static string ReadWhenFree(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (IOException) when (attempt < 5)
            {
                System.Threading.Thread.Sleep(500);
            }
        }
    }

    // Saved "$type" names carry the assembly name; without this the old settings don't load under the new name.
    public static string RewriteAssemblyName(string json) => json
        .Replace($", {OldAssembly}\"", $", {NewAssembly}\"", StringComparison.Ordinal)
        .Replace($", {OldAssembly}]", $", {NewAssembly}]", StringComparison.Ordinal);
}
