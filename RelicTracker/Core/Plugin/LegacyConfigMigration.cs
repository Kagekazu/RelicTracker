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

        try
        {
            var temp = configFile.FullName + ".tmp";
            File.WriteAllText(temp, RewriteAssemblyName(File.ReadAllText(oldFile)));
            File.Move(temp, configFile.FullName);
            Svc.Log.Information("[Reliquary] Copied saved progress from RelicTracker.");
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Could not copy saved progress from RelicTracker.");
        }
    }

    // Saved "$type" names carry the assembly name; without this the old settings don't load under the new name.
    public static string RewriteAssemblyName(string json) => json
        .Replace($", {OldAssembly}\"", $", {NewAssembly}\"", StringComparison.Ordinal)
        .Replace($", {OldAssembly}]", $", {NewAssembly}]", StringComparison.Ordinal);
}
