using System.Net;
using System.Net.Http;
using RelicTracker.Resources;
using RelicTracker.Resources.Integrations;

namespace RelicTracker.Framework;

public sealed class FfxivCollectSnapshot
{
    public static FfxivCollectSnapshot Empty { get; } = new();

    public ulong CharacterId { get; init; }
    public List<FfxivCollectRelic> Owned { get; init; } = [];
}

public sealed class FfxivCollectRelic
{
    [JsonPropertyName("order")]
    public int Order { get; set; }

    [JsonPropertyName("type")]
    public FfxivCollectRelicType? Type { get; set; }
}

public sealed class FfxivCollectRelicType
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
}

internal sealed class FfxivCollectApiError
{
    [JsonPropertyName("error")]
    public string? Error { get; set; }
}

public sealed class FfxivCollectException(string message) : Exception(message);

internal static class FfxivCollectClient
{
    private const string BaseUrl = "https://ffxivcollect.com/api";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(90)
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    static FfxivCollectClient() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("RelicTracker");

    public static async Task<FfxivCollectSnapshot> FetchCharacterRelicsAsync(ulong characterId) =>
        new()
        {
            CharacterId = characterId,
            Owned = await FetchRelicListAsync($"{BaseUrl}/characters/{characterId}/relics/owned").ConfigureAwait(false)
        };

    private static async Task<List<FfxivCollectRelic>> FetchRelicListAsync(string url)
    {
        using var response = await Http.GetAsync(url).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new FfxivCollectException(ParseErrorMessage(response.StatusCode, body));
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            return [];
        }

        return ParseRelicList(body);
    }

    private static List<FfxivCollectRelic> ParseRelicList(string body)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;

        if (root.ValueKind == JsonValueKind.Array)
        {
            return DeserializeRelicList(root.GetRawText());
        }

        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("results", out var results)
            && results.ValueKind == JsonValueKind.Array)
        {
            return DeserializeRelicList(results.GetRawText());
        }

        throw new FfxivCollectException(IntegrationsStrings.UnexpectedResponseFormatFromFfxivCollect);
    }

    private static List<FfxivCollectRelic> DeserializeRelicList(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<FfxivCollectRelic>>(json, JsonOptions) ?? [];
        }
        catch (JsonException ex)
        {
            Svc.Log.Warning(ex, "[RelicTracker] FFXIV Collect relic list did not parse.");
            throw new FfxivCollectException(IntegrationsStrings.FfxivCollectSentRelicDataRelicTrackerCouldntReadTryRecheckLater);
        }
    }

    private static string ParseErrorMessage(HttpStatusCode statusCode, string body)
    {
        try
        {
            var error = JsonSerializer.Deserialize<FfxivCollectApiError>(body, JsonOptions);
            if (!string.IsNullOrWhiteSpace(error?.Error))
            {
                return error.Error;
            }
        }
        catch
        {
        }

        return statusCode switch
        {
            HttpStatusCode.NotFound => IntegrationsStrings.CharacterNotFoundOnFfxivCollect,
            HttpStatusCode.Forbidden => IntegrationsStrings.CharacterOrRelicCollectionIsPrivateOnFfxivCollect,
            var _ => Loc.Format(IntegrationsStrings.FfxivCollectRequestFailedX, (int)statusCode)
        };
    }
}

public sealed class FfxivCollectService
{
    private readonly object gate = new();
    private bool isLoading;
    private DateTime? lastAttemptUtc;
    public ulong LastRequestedId { get; private set; }
    private int refreshGeneration;

    public FfxivCollectSnapshot Snapshot { get; private set; } = FfxivCollectSnapshot.Empty;

    public bool IsLoading
    {
        get
        {
            lock (gate)
            {
                return isLoading;
            }
        }
    }

    public string? StatusMessage { get; private set; }

    public DateTime? LastRefreshUtc { get; private set; }

    public void Refresh(ulong characterId) => Refresh(characterId, false);

    public void ForceRefresh(ulong characterId) => Refresh(characterId, true);

    private void Refresh(ulong characterId, bool force)
    {
        if (characterId == 0)
        {
            StatusMessage = IntegrationsStrings.EnterYourFfxivCollectCharacterId;
            return;
        }

        int generation;
        lock (gate)
        {
            if (isLoading && !force)
            {
                return;
            }

            isLoading = true;
            lastAttemptUtc = DateTime.UtcNow;
            LastRequestedId = characterId;
            generation = ++refreshGeneration;
        }

        StatusMessage = IntegrationsStrings.FetchingFromFfxivCollect;

        Task.Run(async () =>
        {
            try
            {
                var snapshot = await FfxivCollectClient.FetchCharacterRelicsAsync(characterId).ConfigureAwait(false);
                lock (gate)
                {
                    if (generation != refreshGeneration)
                    {
                        return;
                    }

                    Snapshot = snapshot;
                    LastRefreshUtc = DateTime.UtcNow;
                    StatusMessage = null;
                }

                Svc.Log.Information(
                    "[RelicTracker] FFXIV Collect: {Owned} owned for character {CharacterId}.",
                    snapshot.Owned.Count,
                    characterId);
            }
            catch (FfxivCollectException ex)
            {
                lock (gate)
                {
                    if (generation != refreshGeneration)
                    {
                        return;
                    }

                    StatusMessage = ex.Message;
                }

                Svc.Log.Warning("[RelicTracker] FFXIV Collect: {Message}", ex.Message);
            }
            catch (TaskCanceledException)
            {
                lock (gate)
                {
                    if (generation != refreshGeneration)
                    {
                        return;
                    }

                    StatusMessage = IntegrationsStrings.FfxivCollectTimedOutMogVaultProgressStillWorksPressRecheckLater;
                }

                Svc.Log.Warning("[RelicTracker] FFXIV Collect timed out for character {CharacterId}.", characterId);
            }
            catch (Exception ex)
            {
                lock (gate)
                {
                    if (generation != refreshGeneration)
                    {
                        return;
                    }

                    StatusMessage = IntegrationsStrings.CouldNotReachFfxivCollectMogVaultProgressStillWorks;
                }

                Svc.Log.Warning(ex, "[RelicTracker] FFXIV Collect request failed.");
            }
            finally
            {
                lock (gate)
                {
                    if (generation == refreshGeneration)
                    {
                        isLoading = false;
                    }
                }
            }
        });
    }

    public void RefreshIfStale(ulong characterId, TimeSpan maxAge)
    {
        if (characterId == 0 || IsLoading)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (Snapshot.CharacterId != characterId && LastRequestedId != characterId)
        {
            Refresh(characterId);
            return;
        }

        if (lastAttemptUtc is not null && now - lastAttemptUtc.Value < maxAge)
        {
            return;
        }

        if (LastRefreshUtc is not null && now - LastRefreshUtc.Value < maxAge)
        {
            return;
        }

        Refresh(characterId);
    }
}
