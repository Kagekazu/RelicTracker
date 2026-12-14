namespace RelicTracker.IPC;

// AutoRetainer answers the same retainer windows, so it waits while Reliquary is at the bell.
internal static class RetainerHelpersPause
{
    private static bool _suppressed;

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
    }
}
