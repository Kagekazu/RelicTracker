using Dalamud.Plugin.Ipc;
using ECommons.Reflection;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

internal static class QuestionableIpc
{
    private const string InternalName = "Questionable";
    private const long BindRetryMs = 5_000;

    private static ICallGateSubscriber<bool>? _isRunning;
    private static ICallGateSubscriber<string, bool>? _startSingleQuest;
    private static ICallGateSubscriber<string, bool>? _isReadyToAcceptQuest;
    private static ICallGateSubscriber<string, bool>? _isQuestAccepted;
    private static ICallGateSubscriber<string, bool>? _hasQuestPath;
    private static ICallGateSubscriber<string, bool>? _stop;
    private static ICallGateSubscriber<string>? _getStopReason;
    private static ICallGateSubscriber<string>? _getStopKind;
    private static ICallGateSubscriber<string, (bool, string)>? _isQuestLockedReason;
    private static long _lastBindAttemptTick;
    private static bool _started;

    public static bool IsEnabled =>
        DalamudReflector.TryGetDalamudPlugin(InternalName, out _, false, true);

    public static bool IsReady
    {
        get
        {
            EnsureBound();
            return _hasQuestPath?.HasFunction == true && _startSingleQuest?.HasFunction == true;
        }
    }

    public static void Dispose()
    {
        StopOurs();
        _isRunning = null;
        _startSingleQuest = null;
        _isReadyToAcceptQuest = null;
        _isQuestAccepted = null;
        _hasQuestPath = null;
        _stop = null;
        _getStopReason = null;
        _getStopKind = null;
        _isQuestLockedReason = null;
        _lastBindAttemptTick = 0;
    }

    public static bool HasPath(uint questId) => Ask(_hasQuestPath, questId);

    public static bool CanStart(uint questId) => Ask(_isQuestAccepted, questId) || Ask(_isReadyToAcceptQuest, questId);

    public static bool TryStart(uint questId, out string? error)
    {
        error = null;
        if (!IsReady)
        {
            error = IntegrationsStrings.QuestionableIsntLoaded;
            return false;
        }

        if (IsRunning())
        {
            error = IntegrationsStrings.QuestionableIsAlreadyRunning;
            return false;
        }

        try
        {
            if (_startSingleQuest!.InvokeFunc(questId.ToString()))
            {
                _started = true;
                return true;
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Questionable.StartSingleQuest failed for {QuestId}.", questId);
        }

        error = IntegrationsStrings.QuestionableDidntStartThisQuest;
        return false;
    }

    public static bool IsRunning()
    {
        try
        {
            return IsReady && _isRunning?.InvokeFunc() == true;
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] Questionable.IsRunning failed.");
            return false;
        }
    }

    public static string? StopReason()
    {
        try
        {
            if (_getStopKind?.HasFunction == true && _getStopKind.InvokeFunc() == "Finished")
            {
                return null;
            }

            var reason = _getStopReason?.InvokeFunc();
            return string.IsNullOrWhiteSpace(reason) ? null : reason;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // Questionable's Stop ends every run, so only send it while our quest is the one running.
    public static void StopOurs()
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        if (!IsRunning() || _stop == null)
        {
            return;
        }

        try
        {
            _stop.InvokeFunc("Reliquary");
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] Questionable.Stop failed.");
        }
    }

    public static void Finished() => _started = false;

    public static string? LockedReason(uint questId)
    {
        try
        {
            if (!IsReady || _isQuestLockedReason?.HasFunction != true)
            {
                return null;
            }

            var (locked, reason) = _isQuestLockedReason.InvokeFunc(questId.ToString());
            return locked && !string.IsNullOrWhiteSpace(reason) ? reason : null;
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] Questionable.IsQuestLockedReason failed for {QuestId}.", questId);
            return null;
        }
    }

    private static bool Ask(ICallGateSubscriber<string, bool>? gate, uint questId)
    {
        if (!IsReady || gate == null)
        {
            return false;
        }

        try
        {
            return gate.InvokeFunc(questId.ToString());
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] Questionable call failed for {QuestId}.", questId);
            return false;
        }
    }

    private static void EnsureBound()
    {
        if (_hasQuestPath != null)
        {
            return;
        }

        long now = Environment.TickCount64;
        if (_lastBindAttemptTick != 0 && now - _lastBindAttemptTick < BindRetryMs)
        {
            return;
        }

        _lastBindAttemptTick = now;
        if (!IsEnabled)
        {
            return;
        }

        try
        {
            _isRunning = Svc.PluginInterface.GetIpcSubscriber<bool>("Questionable.IsRunning");
            _startSingleQuest = Svc.PluginInterface.GetIpcSubscriber<string, bool>("Questionable.StartSingleQuest");
            _isReadyToAcceptQuest = Svc.PluginInterface.GetIpcSubscriber<string, bool>("Questionable.IsReadyToAcceptQuest");
            _isQuestAccepted = Svc.PluginInterface.GetIpcSubscriber<string, bool>("Questionable.IsQuestAccepted");
            _stop = Svc.PluginInterface.GetIpcSubscriber<string, bool>("Questionable.Stop");
            _getStopReason = Svc.PluginInterface.GetIpcSubscriber<string>("Questionable.GetStopReason");
            _getStopKind = Svc.PluginInterface.GetIpcSubscriber<string>("Questionable.GetStopKind");
            _isQuestLockedReason = Svc.PluginInterface.GetIpcSubscriber<string, (bool, string)>("Questionable.IsQuestLockedReason");
            _hasQuestPath = Svc.PluginInterface.GetIpcSubscriber<string, bool>("Questionable.HasQuestPath");
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] Questionable IPC not available yet.");
        }
    }
}
