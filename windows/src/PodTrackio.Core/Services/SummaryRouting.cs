using System.Text.Json;
using PodTrackio.Core.Models;

namespace PodTrackio.Core.Services;

/// <summary>
/// Requester side of Helpers/SummaryRouting.swift. Windows never runs a model: summaries and Quirky
/// answers are enqueued for the account's (or, for a team member, the manager's) Mac, polled with
/// advance_summary_request, and returned. A `failed` job surfaces its error_message. A `cloud` status
/// (the owner's Mac is offline) is cancelled and reported, because Windows has no fallback.
/// </summary>
public sealed class SummaryRouting(SupabaseClient client, AuthService auth, LocalStore store)
{
    public const string MacOfflineMessage =
        "Your PodTrackio Mac is offline, so this can't run right now. Open PodTrackio on the Mac and try again.";

    public TimeSpan SummaryPollInterval { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan QuirkyPollInterval { get; init; } = TimeSpan.FromSeconds(2);

    private sealed class Pending
    {
        public Guid Id { get; set; }
        public SummaryEpisode Episode { get; set; } = new();
        public Guid Owner { get; set; }
    }

    public string DeviceID => store.LoadPreferences().DeviceID;

    public static string? TranscriptString(TranscriptDocument? document) =>
        document is null ? null : JsonSerializer.Serialize(document, Json.Fingerprint);

    public static TranscriptDocument? Transcript(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        try { return JsonSerializer.Deserialize<TranscriptDocument>(value, Json.Local); }
        catch (JsonException) { return null; }
    }

    private Pending? LoadPending(Guid owner)
    {
        var json = store.LoadPreferences().PendingSummaryJson;
        if (json is null) return null;
        try { var p = JsonSerializer.Deserialize<Pending>(json); return p?.Owner == owner ? p : null; }
        catch (JsonException) { return null; }
    }

    private void SavePending(Pending? pending)
    {
        var prefs = store.LoadPreferences();
        prefs.PendingSummaryJson = pending is null ? null : JsonSerializer.Serialize(pending);
        store.SavePreferences(prefs);
    }

    public Guid? PendingEpisode => auth.UserId is { } owner ? LoadPending(owner)?.Episode.Id : null;

    public async Task<PodcastSummary> Generate(Podcast podcast, TranscriptDocument? transcript, Action<string> progress, CancellationToken ct)
    {
        if (auth.UserId is not { } owner) throw new SummaryRoutingException("Sign in to request a summary from your Mac.");
        var existing = LoadPending(owner);
        var request = existing?.Episode.Id == podcast.Id ? existing : new Pending { Id = Guid.NewGuid(), Episode = SummaryEpisode.From(podcast), Owner = owner };
        SavePending(request);
        progress("Contacting your Mac…");
        if (transcript is not null) store.SaveTranscript(transcript);
        var input = transcript ?? store.LoadTranscript(podcast.Id);
        var requester = DeviceID;
        try
        {
            // Enqueue is idempotent, including a retry after a lost response or an app restart.
            var job = await client.EnqueueSummary(request.Id, requester, request.Episode, TranscriptString(input), ct).ConfigureAwait(false);
            if (existing?.Id == request.Id) job = await client.AdvanceSummary(request.Id, requester, ct).ConfigureAwait(false);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (auth.UserId != owner) throw new OperationCanceledException();
                switch (job.Status)
                {
                    case SummaryJobStatus.Completed:
                        var summary = job.Result?.ToModel() ?? throw new SummaryRoutingException("Summary routing is unavailable. Reconnect and try again.");
                        if (Transcript(job.InputTranscript) is { } doc && doc.PodcastID == podcast.Id) store.SaveTranscript(doc);
                        SavePending(null);
                        return summary;
                    case SummaryJobStatus.Queued or SummaryJobStatus.Processing:
                        progress(string.IsNullOrEmpty(job.Progress) ? "Waiting for your Mac" : job.Progress);
                        await Task.Delay(SummaryPollInterval, ct).ConfigureAwait(false);
                        job = await client.AdvanceSummary(request.Id, requester, ct).ConfigureAwait(false);
                        break;
                    case SummaryJobStatus.Cloud:
                        // The macOS/iOS requester would generate with Groq here. Windows does not.
                        await TryCancel(request.Id, requester).ConfigureAwait(false);
                        SavePending(null);
                        throw new SummaryRoutingException(MacOfflineMessage);
                    case SummaryJobStatus.Failed:
                        SavePending(null);
                        throw new SummaryRoutingException(job.ErrorMessage ?? "Summary generation failed. Try again.");
                    default:
                        SavePending(null);
                        throw new SummaryRoutingException("Summary request cancelled.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (auth.UserId == owner) { await TryCancel(request.Id, requester).ConfigureAwait(false); SavePending(null); }
            throw;
        }
    }

    public async Task<QuirkyReply> Answer(Podcast podcast, QuirkyRequest chat, Action<string> progress, CancellationToken ct)
    {
        if (auth.UserId is not { } owner) throw new SummaryRoutingException("Sign in to ask Quirky through your Mac.");
        var requester = DeviceID;
        progress("Checking your Mac…");
        try
        {
            var job = await client.EnqueueQuirky(chat.Id, requester, SummaryEpisode.From(podcast), chat,
                TranscriptString(store.LoadTranscript(podcast.Id)), ct).ConfigureAwait(false);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (auth.UserId != owner) throw new OperationCanceledException();
                switch (job.Status)
                {
                    case SummaryJobStatus.Completed:
                        var reply = job.QuirkyReply ?? throw new SummaryRoutingException("Summary routing is unavailable. Reconnect and try again.");
                        if (Transcript(job.InputTranscript) is { } doc && doc.PodcastID == podcast.Id) store.SaveTranscript(doc);
                        return reply;
                    case SummaryJobStatus.Queued or SummaryJobStatus.Processing:
                        progress(string.IsNullOrEmpty(job.Progress) ? "Waiting for Apple Intelligence on your Mac…" : job.Progress);
                        await Task.Delay(QuirkyPollInterval, ct).ConfigureAwait(false);
                        job = await client.AdvanceSummary(chat.Id, requester, ct).ConfigureAwait(false);
                        break;
                    case SummaryJobStatus.Cloud:
                        await TryCancel(chat.Id, requester).ConfigureAwait(false);
                        throw new SummaryRoutingException(MacOfflineMessage);
                    case SummaryJobStatus.Failed:
                        throw new SummaryRoutingException(job.ErrorMessage ?? "Quirky could not answer. Try again.");
                    default:
                        throw new OperationCanceledException();
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (auth.UserId == owner) await TryCancel(chat.Id, requester).ConfigureAwait(false);
            throw;
        }
    }

    private async Task TryCancel(Guid id, string requester)
    {
        try { await client.CancelSummary(id, requester).ConfigureAwait(false); }
        catch (Exception e) when (e is HttpRequestException or SupabaseException or TaskCanceledException) { }
    }
}
