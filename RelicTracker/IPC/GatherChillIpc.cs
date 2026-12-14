using ECommons.EzIpcManager;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.IPC;

internal static class GatherChillIpc
{
    private const string InternalName = "GatherChill";
    private const int RequiredApiVersion = 5;
    private const int JobRunning = 1;
    private const int JobStopping = 2;
    private const int JobFailed = 4;
    private const string JobOwner = "Reliquary";

    [EzIPC] private static Func<int> ApiVersion { get; set; } = null!;
    [EzIPC("IsBusy")] private static Func<bool> Busy { get; set; } = null!;
    [EzIPC("CanGather", wrapper: SafeWrapper.None)] private static Func<uint, bool> HasRoute { get; set; } = null!;
    [EzIPC] private static Func<string, uint, int, (int Result, Guid JobId, string? Message)> StartJob { get; set; } = null!;
    [EzIPC] private static Func<Guid, (int State, int Gathered, int Wanted, string? Message)> GetJob { get; set; } = null!;
    [EzIPC("CancelJob")] private static Func<string, Guid, bool> Cancel { get; set; } = null!;
    private static Guid _jobId;
    private static string? _jobFailure;
    private static (int Gathered, int Wanted) _jobProgress;
    private static readonly Dictionary<uint, bool> CanGatherCache = [];

    static GatherChillIpc() => EzIPC.Init(typeof(GatherChillIpc), InternalName, SafeWrapper.AnyException);

    public static bool IsInstalled => IpcGate.IsInstalled(InternalName);

    public static bool IsEnabled => IpcGate.IsLoaded(InternalName);

    public static bool IsReady => ApiVersion() >= RequiredApiVersion;

    public static bool IsBusy() => IsReady && Busy();

    // Cached until Gather & Chill goes away; routes rarely change.
    public static bool CanGather(uint itemId)
    {
        if (!IsReady)
        {
            CanGatherCache.Clear();
            return false;
        }

        // A failed call must not be remembered as "no route".
        try
        {
            return CanGatherCache.TryGetValue(itemId, out var cached) ? cached : CanGatherCache[itemId] = HasRoute(itemId);
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] GatherChill.CanGather failed for {ItemId}.", itemId);
            return false;
        }
    }

    public static bool TryStartJob(uint itemId, uint amount, out string? error)
    {
        error = null;
        if (!IsReady)
        {
            error = IntegrationsStrings.GatherAndChillsTemporaryJobsArentAvailable;
            return false;
        }

        // A call that failed answers result 0 (started) with an empty job ID.
        var (result, jobId, message) = StartJob(JobOwner, itemId, (int)amount);
        if (result == 0 && jobId != Guid.Empty)
        {
            _jobFailure = null;
            _jobProgress = (0, (int)amount);
            _jobId = jobId;
            return true;
        }

        Svc.Log.Debug("[Reliquary] GatherChill.StartJob refused {ItemId}: {Result} {Message}", itemId, result, message ?? string.Empty);
        error = result switch
        {
            1 => IntegrationsStrings.GatherAndChillIsAlreadyGathering,
            2 => IntegrationsStrings.GatherAndChillHasNoGatheringRouteForThisItem,
            4 => IntegrationsStrings.GatherAndChillIsntReadyLogInAndTryAgain,
            _ => IntegrationsStrings.GatherAndChillDidntStartGatheringTryAgain,
        };
        return false;
    }

    public static bool IsOwnJobActive()
    {
        if (_jobId == Guid.Empty)
        {
            return false;
        }

        var job = GetJob(_jobId);
        _jobProgress = (job.Gathered, job.Wanted);
        _jobFailure = job.State == JobFailed && !string.IsNullOrWhiteSpace(job.Message) ? job.Message : null;
        return job.State is JobRunning or JobStopping;
    }

    public static string? JobFailure() => _jobFailure;

    public static (int Gathered, int Wanted) JobProgress() => _jobProgress;

    public static void CancelOwnJob()
    {
        if (_jobId != Guid.Empty)
        {
            Cancel(JobOwner, _jobId);
        }
    }
}
