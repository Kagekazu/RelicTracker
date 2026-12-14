namespace RelicTracker.IPC;

// YesAlready answers the same windows Reliquary does, so it waits for the whole run.
internal static class YesAlreadyPause
{
    private const string Key = "YesAlready.StopRequests";
    private const string Name = "Reliquary";

    private static bool _held;
    private static HashSet<string>? _requests;

    public static void Set(bool hold)
    {
        if (hold == _held)
        {
            return;
        }

        _held = hold;
        try
        {
            if (hold)
            {
                _requests = Svc.PluginInterface.GetOrCreateData<HashSet<string>>(Key, () => []);
                _requests.Add(Name);
            }
            else if (_requests is not null)
            {
                _requests.Remove(Name);
                _requests = null;
                Svc.PluginInterface.RelinquishData(Key);
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Couldn't pause or resume YesAlready.");
        }
    }
}
