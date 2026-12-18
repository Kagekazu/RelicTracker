using ECommons.EzIpcManager;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

internal static class QuestionableIpc
{
    private const string InternalName = "Questionable";

    [EzIPC("IsRunning")] private static Func<bool> Running { get; set; } = null!;
    [EzIPC] private static Func<string, bool> StartSingleQuest { get; set; } = null!;
    [EzIPC] private static Func<string, bool> IsReadyToAcceptQuest { get; set; } = null!;
    [EzIPC] private static Func<string, bool> IsQuestAccepted { get; set; } = null!;
    [EzIPC] private static Func<string, bool> CanRedoQuest { get; set; } = null!;
    [EzIPC] private static Func<string, bool> HasQuestPath { get; set; } = null!;
    [EzIPC] private static Func<string, bool> Stop { get; set; } = null!;
    [EzIPC] private static Func<string?> GetStopReason { get; set; } = null!;
    [EzIPC] private static Func<string?> GetStopKind { get; set; } = null!;
    [EzIPC] private static Func<string, (bool Locked, string? Reason)> IsQuestLockedReason { get; set; } = null!;
    private static bool _started;
    private static (DateTime Written, bool Runs) _duties;

    static QuestionableIpc() => EzIPC.Init(typeof(QuestionableIpc), InternalName, SafeWrapper.AnyException);

    public static bool IsEnabled => IpcGate.IsLoaded(InternalName);

    public static bool IsReady => IpcGate.HasFunction("Questionable.HasQuestPath");

    public static bool HasPath(uint questId) => HasQuestPath(questId.ToString());

    public static bool CanStart(uint questId) => IsQuestAccepted(questId.ToString()) || IsReadyToAcceptQuest(questId.ToString()) || CanRedoQuest(questId.ToString());

    public static bool TryStart(uint questId, out string? error)
    {
        error = !IsReady ? IntegrationsStrings.QuestionableIsntLoaded
            : Running() ? IntegrationsStrings.QuestionableIsAlreadyRunning
            : !StartSingleQuest(questId.ToString()) ? IntegrationsStrings.QuestionableDidntStartThisQuest
            : null;
        _started |= error is null;
        return error is null;
    }

    public static bool IsRunning() => Running();

    public static string? StopReason() =>
        GetStopKind() != "Finished" && GetStopReason() is { } reason && !string.IsNullOrWhiteSpace(reason) ? reason : null;

    // Questionable's Stop ends every run, so only send it while our quest is the one running.
    public static void StopOurs()
    {
        if (_started && Running())
        {
            Stop("Reliquary");
        }

        _started = false;
    }

    public static void Finished() => _started = false;

    // Unreadable settings count as on: the quest then stops with Questionable's own reason.
    public static bool RunsDuties()
    {
        try
        {
            var settings = new FileInfo(Path.Combine(Svc.PluginInterface.ConfigFile.DirectoryName ?? string.Empty, InternalName + ".json"));
            if (!settings.Exists)
            {
                return true;
            }

            if (_duties.Written != settings.LastWriteTimeUtc)
            {
                _duties = (settings.LastWriteTimeUtc, QuestionableSettings.RunsDuties(File.ReadAllText(settings.FullName)));
            }

            return _duties.Runs;
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Could not read Questionable's duty settings.");
            return true;
        }
    }

    public static string? LockedReason(uint questId) =>
        IsQuestLockedReason(questId.ToString()) is (true, { } reason) && !string.IsNullOrWhiteSpace(reason) ? reason : null;
}

internal static class QuestionableSettings
{
    public static bool RunsDuties(string settings)
    {
        using var json = JsonDocument.Parse(settings);
        var duties = json.RootElement.GetProperty("Duties");
        return duties.GetProperty("RunInstancedContentWithAutoDuty").GetBoolean() && duties.GetProperty("RunUnsynced").GetBoolean();
    }
}
