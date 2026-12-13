using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using PodTrackio.Core.Models;

namespace PodTrackio.Core.Services;

public sealed class ProviderException(string message) : Exception(message);

/// <summary>Port of TranscriptAPIClient.swift (the user's own key, kept in Credential Manager).</summary>
public sealed class TranscriptApiClient(HttpClient? http = null)
{
    private readonly HttpClient _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(90) };

    public async Task<List<TranscriptSegment>> FetchTranscript(string videoId, string? apiKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) throw new ProviderException("Add your TranscriptAPI key in Settings to fetch transcripts automatically.");
        var url = "https://transcriptapi.com/api/v2/youtube/transcript?video_url=" + Uri.EscapeDataString(videoId) +
                  "&format=json&include_timestamp=true&language=" + Uri.EscapeDataString("en,asr");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        HttpResponseMessage response;
        try { response = await _http.SendAsync(request, ct).ConfigureAwait(false); }
        catch (HttpRequestException) { throw new ProviderException("You appear to be offline. Reconnect and try again."); }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized) throw new ProviderException("TranscriptAPI rejected this API key. Check it in Settings.");
            if (!response.IsSuccessStatusCode)
            {
                string? message = null;
                try { var o = JsonNode.Parse(text) as JsonObject; message = (string?)(o?["message"] ?? o?["error"]); } catch (JsonException) { }
                throw new ProviderException(message ?? $"TranscriptAPI returned HTTP {(int)response.StatusCode}.");
            }
            try
            {
                var segments = (JsonNode.Parse(text)?["transcript"] as JsonArray ?? [])
                    .Select(s => new TranscriptSegment
                    {
                        Text = (string?)s?["text"] ?? "", StartSeconds = (double?)s?["start"] ?? 0, DurationSeconds = (double?)s?["duration"],
                    })
                    .Where(s => !string.IsNullOrWhiteSpace(s.Text)).ToList();
                if (segments.Count == 0) throw new ProviderException("TranscriptAPI returned an unreadable transcript.");
                return segments;
            }
            catch (JsonException) { throw new ProviderException("TranscriptAPI returned an unreadable transcript."); }
        }
    }

    public static TranscriptDocument Document(Guid podcastId, List<TranscriptSegment> segments) => new()
    {
        PodcastID = podcastId, Source = TranscriptSource.TranscriptAPI,
        Text = string.Join(" ", segments.Select(s => s.Text.Trim())), Segments = segments, CreatedAt = Clock.Now(),
    };
}

/// <summary>
/// Groq client with the user's own key: key check and Whisper transcription of downloaded audio
/// (the same endpoints as GroqClient.swift). Summaries and Quirky are not generated here.
/// </summary>
public sealed class GroqClient(HttpClient? http = null)
{
    private readonly HttpClient _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
    private const string BaseUrl = "https://api.groq.com/openai/v1";

    public async Task TestConnection(string apiKey, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, BaseUrl + "/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new ProviderException("Groq rejected this API key.");
        if (!response.IsSuccessStatusCode) throw new ProviderException($"Groq returned HTTP {(int)response.StatusCode}.");
    }

    public async Task<TranscriptDocument> Transcribe(Guid podcastId, string filePath, string apiKey, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("whisper-large-v3-turbo"), "model");
        form.Add(new StringContent("verbose_json"), "response_format");
        var file = new StreamContent(File.OpenRead(filePath));
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/mp4");
        form.Add(file, "file", Path.GetFileName(filePath));
        using var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/audio/transcriptions") { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new ProviderException($"Groq transcription failed (HTTP {(int)response.StatusCode}).");
        var json = JsonNode.Parse(text);
        var segments = (json?["segments"] as JsonArray ?? []).Select(s => new TranscriptSegment
        {
            Text = ((string?)s?["text"] ?? "").Trim(), StartSeconds = (double?)s?["start"] ?? 0,
            DurationSeconds = (double?)s?["end"] - (double?)s?["start"],
        }).Where(s => s.Text.Length > 0).ToList();
        return new TranscriptDocument
        {
            PodcastID = podcastId, Source = TranscriptSource.GroqWhisper, Text = (string?)json?["text"] ?? "", Segments = segments, CreatedAt = Clock.Now(),
        };
    }
}
