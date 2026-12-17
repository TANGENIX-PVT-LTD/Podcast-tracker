using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PodTrackio.Core.Models;

namespace PodTrackio.Core.Services;

public sealed class SupabaseException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>
/// Port of Helpers/SupabaseClient.swift: PostgREST tables and RPCs with the same paths, filters,
/// headers ("Prefer: resolution=merge-duplicates") and batch sizes.
/// </summary>
public sealed class SupabaseClient(AppConfig config, AuthService auth, HttpClient? http = null)
{
    private readonly HttpClient _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    private string UserId => auth.UserId?.ToString("D").ToUpperInvariant() ?? "";

    private Uri Url(string path, params (string Key, string Value)[] query)
    {
        var builder = new StringBuilder(config.SupabaseUrl.TrimEnd('/')).Append('/').Append(path);
        for (var i = 0; i < query.Length; i++)
            builder.Append(i == 0 ? '?' : '&').Append(Uri.EscapeDataString(query[i].Key)).Append('=').Append(Uri.EscapeDataString(query[i].Value));
        return new Uri(builder.ToString());
    }

    private async Task<string> Send(HttpMethod method, Uri url, string? body = null, Dictionary<string, string>? headers = null, bool retry = true, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.TryAddWithoutValidation("apikey", config.SupabaseAnonKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken ?? config.SupabaseAnonKey);
        foreach (var (k, v) in headers ?? []) request.Headers.TryAddWithoutValidation(k, v);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        // On 401, attempt one token refresh and retry.
        if (response.StatusCode == HttpStatusCode.Unauthorized && retry && await auth.RefreshAccessToken().ConfigureAwait(false))
            return await Send(method, url, body, headers, false, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new SupabaseException((int)response.StatusCode, string.IsNullOrWhiteSpace(text) ? "Unknown error" : text);
        return text;
    }

    private static readonly Dictionary<string, string> MergeDuplicates = new() { ["Prefer"] = "resolution=merge-duplicates" };

    /// Injects "user_id" into every object of an encoded array (addUserIdToArray).
    private string WithUserId<T>(IEnumerable<T> rows)
    {
        var array = JsonSerializer.SerializeToNode(rows.ToList(), Json.Remote)!.AsArray();
        foreach (var item in array) item!.AsObject()["user_id"] = UserId;
        return array.ToJsonString(Json.Remote);
    }

    private Task<string> FetchOwnedRows(string table, CancellationToken ct = default) =>
        Send(HttpMethod.Get, Url($"rest/v1/{table}", ("select", "*"), ("user_id", $"eq.{UserId}")), ct: ct);

    private async Task UpsertOwnedRows<T>(IReadOnlyCollection<T> rows, string table, CancellationToken ct = default)
    {
        if (rows.Count == 0) return;
        await Send(HttpMethod.Post, Url($"rest/v1/{table}"), WithUserId(rows), MergeDuplicates, ct: ct).ConfigureAwait(false);
    }

    public Task UpsertWatchProofs(IReadOnlyCollection<WatchProof> proofs, CancellationToken ct = default) =>
        UpsertOwnedRows(proofs, "watch_proofs", ct);

    // MARK: Podcasts
    public async Task<List<Podcast>> FetchPodcasts(CancellationToken ct = default) =>
        Json.Deserialize<List<PodcastDto>>(await FetchOwnedRows("podcasts", ct).ConfigureAwait(false))!.Select(d => d.ToModel()).ToList();

    public async Task UpsertPodcasts(IReadOnlyCollection<Podcast> podcasts, IReadOnlyCollection<LearningCategory> categories, CancellationToken ct = default)
    {
        if (podcasts.Count == 0) return;
        var names = categories.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First().Name);
        var rows = podcasts.Select(p => PodcastDto.From(p, names.GetValueOrDefault(p.CategoryID) ?? "General")).ToList();
        // Batches of 10 keep requests under the hosted gateway's timeout (same as macOS).
        for (var start = 0; start < rows.Count; start += 10)
            await Send(HttpMethod.Post, Url("rest/v1/podcasts"), WithUserId(rows.Skip(start).Take(10)), MergeDuplicates, ct: ct).ConfigureAwait(false);
    }

    public Task DeletePodcast(Guid id) => Send(HttpMethod.Delete, Url("rest/v1/podcasts", ("id", $"eq.{id.ToString().ToUpperInvariant()}")));

    // MARK: Collections
    public async Task<List<PodcastCollection>> FetchCollections(CancellationToken ct = default) =>
        Json.Deserialize<List<CollectionDto>>(await FetchOwnedRows("podcast_collections", ct).ConfigureAwait(false))!.Select(d => d.ToModel()).ToList();

    public async Task UpsertCollections(IReadOnlyCollection<PodcastCollection> collections, CancellationToken ct = default)
    {
        foreach (var c in collections)
            await Send(HttpMethod.Post, Url("rest/v1/podcast_collections"), WithUserId([CollectionDto.From(c)]), MergeDuplicates, ct: ct).ConfigureAwait(false);
    }

    public Task DeleteCollection(Guid id) => Send(HttpMethod.Delete, Url("rest/v1/podcast_collections", ("id", $"eq.{id.ToString().ToUpperInvariant()}")));

    // MARK: Stats
    public async Task<UserStats?> FetchStats(CancellationToken ct = default)
    {
        var text = await Send(HttpMethod.Get, Url("rest/v1/user_stats", ("id", $"eq.{UserId}"), ("select", "*")), ct: ct).ConfigureAwait(false);
        return Json.Deserialize<List<UserStatsDto>>(text)!.FirstOrDefault()?.ToModel();
    }

    public Task UpsertStats(UserStats stats, CancellationToken ct = default)
    {
        var json = JsonSerializer.SerializeToNode(UserStatsDto.From(stats), Json.Remote)!.AsObject();
        json["id"] = UserId; // the stats row is keyed by the user's UUID
        return Send(HttpMethod.Post, Url("rest/v1/user_stats"), json.ToJsonString(Json.Remote), MergeDuplicates, ct: ct);
    }

    // MARK: Learning workspace
    public async Task<List<LearningCategory>> FetchCategories(CancellationToken ct = default) =>
        Json.Deserialize<List<CategoryDto>>(await FetchOwnedRows("categories", ct).ConfigureAwait(false))!.Select(d => d.ToModel()).ToList();

    public Task UpsertCategories(IReadOnlyCollection<LearningCategory> categories, CancellationToken ct = default) =>
        UpsertOwnedRows(categories.Select(CategoryDto.From).ToList(), "categories", ct);

    public async Task<List<DailyLearningActivity>> FetchActivities(CancellationToken ct = default) =>
        Json.Deserialize<List<ActivityDto>>(await FetchOwnedRows("daily_learning_activity", ct).ConfigureAwait(false))!.Select(d => d.ToModel()).ToList();

    public Task UpsertActivities(IReadOnlyCollection<DailyLearningActivity> activities, CancellationToken ct = default) =>
        UpsertOwnedRows(activities.Select(ActivityDto.From).ToList(), "daily_learning_activity", ct);

    public async Task<List<PodcastSummary>> FetchSummaries(CancellationToken ct = default) =>
        Json.Deserialize<List<SummaryDto>>(await FetchOwnedRows("podcast_summaries", ct).ConfigureAwait(false))!.Select(d => d.ToModel()).ToList();

    public async Task UpsertSummaries(IReadOnlyCollection<PodcastSummary> summaries, CancellationToken ct = default)
    {
        if (summaries.Count == 0) return;
        var rows = JsonSerializer.SerializeToNode(summaries.Select(SummaryDto.From).ToList(), Json.Remote);
        await Rpc("merge_summary_rows", new JsonObject { ["p_rows"] = rows }, ct).ConfigureAwait(false);
    }

    public Task ReassignAndDeleteCategory(string id, string? replacementId) =>
        Rpc("reassign_and_delete_category", new JsonObject { ["category_to_delete"] = id, ["replacement_category"] = replacementId });

    public async Task<HabitSyncResponse> SyncHabitLoop(HabitLoop loop, string? purchase = null, string? purchaseId = null, CancellationToken ct = default)
    {
        if (UserId.Length == 0 || !string.Equals(loop.OwnerID, UserId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Habit data belongs to a different account. Reopen the workspace before syncing.");
        var body = new JsonObject
        {
            ["_events"] = JsonSerializer.SerializeToNode(loop.Events, Json.Remote),
            ["_legacy_xp"] = loop.LegacyXP,
            ["_started_day"] = loop.StartedDay,
            ["_purchase"] = purchase,
            ["_purchase_id"] = purchaseId,
            ["_day"] = LearningCalendar.DateKey(Clock.Now()),
        };
        return Json.Deserialize<HabitSyncResponse>(await Rpc("sync_habit_loop", body, ct).ConfigureAwait(false))!;
    }

    public Task<string> Rpc(string function, JsonObject parameters, CancellationToken ct = default) =>
        Send(HttpMethod.Post, Url($"rest/v1/rpc/{function}"), parameters.ToJsonString(Json.Remote), ct: ct);

    // MARK: Summary / Quirky routing (requester side only: Windows never executes jobs)
    private static SummaryJob Job(string text) =>
        Json.Deserialize<List<SummaryJob>>(text)!.FirstOrDefault() ?? throw new SummaryRoutingException("This summary request is no longer active. Try again.");

    public async Task<SummaryJob> EnqueueSummary(Guid id, string requester, SummaryEpisode episode, string? transcript, CancellationToken ct = default) =>
        Job(await Rpc("enqueue_summary_request", new JsonObject
        {
            ["p_id"] = id.ToString().ToUpperInvariant(), ["p_requester"] = requester,
            ["p_episode"] = JsonSerializer.SerializeToNode(episode, Json.Remote), ["p_transcript"] = transcript,
        }, ct).ConfigureAwait(false));

    public async Task<SummaryJob> AdvanceSummary(Guid id, string requester, CancellationToken ct = default) =>
        Job(await Rpc("advance_summary_request", new JsonObject { ["p_id"] = id.ToString().ToUpperInvariant(), ["p_requester"] = requester }, ct).ConfigureAwait(false));

    public Task CancelSummary(Guid id, string requester) =>
        Rpc("cancel_summary_request", new JsonObject { ["p_id"] = id.ToString().ToUpperInvariant(), ["p_requester"] = requester });

    public async Task<SummaryJob> EnqueueQuirky(Guid id, string requester, SummaryEpisode episode, QuirkyRequest chat, string? transcript, CancellationToken ct = default) =>
        Job(await Rpc("enqueue_quirky_request", new JsonObject
        {
            ["p_id"] = id.ToString().ToUpperInvariant(), ["p_requester"] = requester,
            ["p_episode"] = JsonSerializer.SerializeToNode(episode, Json.Remote),
            ["p_chat"] = JsonSerializer.SerializeToNode(chat, Json.Remote), ["p_transcript"] = transcript,
        }, ct).ConfigureAwait(false));

    // MARK: Team link (20261214090000_team_link.sql)
    public async Task<List<MemberAssignment>> FetchMyAssignments(CancellationToken ct = default)
    {
        var text = await Send(HttpMethod.Get, Url("rest/v1/member_assignments", ("select", "*"), ("member_id", $"eq.{UserId}"), ("order", "created_at.desc")), ct: ct).ConfigureAwait(false);
        return Json.Deserialize<List<MemberAssignment>>(text) ?? [];
    }

    public async Task<ManagerInfo?> MyManager(CancellationToken ct = default) =>
        Json.Deserialize<List<ManagerInfo>>(await Rpc("my_manager", [], ct).ConfigureAwait(false))?.FirstOrDefault();

    public Task UpdateAssignmentStatus(Guid id, string status) =>
        Rpc("update_assignment_status", new JsonObject { ["p_id"] = id.ToString(), ["p_status"] = status });

    public async Task<SharedSummaryResult?> SharedSummaryForVideo(string videoId, CancellationToken ct = default)
    {
        var text = await Rpc("shared_summary_for_video", new JsonObject { ["p_video_id"] = videoId }, ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(text) || text.Trim() == "null" ? null : Json.Deserialize<SharedSummaryResult>(text);
    }
}

public sealed class SummaryRoutingException(string message) : Exception(message);
