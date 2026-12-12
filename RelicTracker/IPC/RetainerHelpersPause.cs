namespace RelicTracker.IPC;

// AutoRetainer and YesAlready answer the same retainer windows, so they wait while Reliquary is at the bell.
internal static class RetainerHelpersPause
{
    private const string Name = "Reliquary";

    private static bool _suppressed;
    private static HashSet<string>? _yesAlready;

    public static void Hold()
    {
        try
        {
            var getSuppressed = Svc.PluginInterface.GetIpcSubscriber<bool>("AutoRetainer.GetSuppressed");
            if (getSuppressed.HasFunction && !getSuppressed.InvokeFunc())
            {
                Svc.PluginInterface.GetIpcSubscriber<bool, object>("AutoRetainer.SetSuppressed").InvokeAction(true);
                _suppressed = true;
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] Couldn't pause AutoRetainer.");
        }

        if (_yesAlready is null && Svc.PluginInterface.TryGetData<HashSet<string>>("YesAlready.StopRequests", out var requests))
        {
            _yesAlready = requests;
            requests.Add(Name);
        }
    }

    public static void Release()
    {
        if (_suppressed)
        {
            _suppressed = false;
            try
            {
                Svc.PluginInterface.GetIpcSubscriber<bool, object>("AutoRetainer.SetSuppressed").InvokeAction(false);
            }
            catch (Exception ex)
            {
                Svc.Log.Debug(ex, "[Reliquary] Couldn't resume AutoRetainer.");
            }
        }

        if (_yesAlready is not null)
        {
            _yesAlready.Remove(Name);
            _yesAlready = null;
            Svc.PluginInterface.RelinquishData("YesAlready.StopRequests");
        }
    }
}
