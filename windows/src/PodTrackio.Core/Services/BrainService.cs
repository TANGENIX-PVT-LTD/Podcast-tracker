using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PodTrackio.Core.Models;

namespace PodTrackio.Core.Services;

/// <summary>
/// Port of Helpers/BrainStore.swift. Like macOS, Brain answers come from Groq with the user's own key
/// (it is not on-device AI). The answer arrives whole instead of streamed.
/// </summary>
public sealed class BrainService
{
    private readonly string _path;
    private readonly ISecretStore _secrets;
    private readonly HttpClient _http;
    private readonly bool _readable = true;
    private BrainIndex _index = new([]);
    private (string Key, HashSet<string> Ids, DateTimeOffset At)? _models;
    private const string BaseUrl = "https://api.groq.com/openai/v1";

    public BrainState State { get; } = new();
    public string? Error { get; set; }
    public bool Busy { get; private set; }
    public bool NeedsKey { get; private set; }
    public IReadOnlyList<BrainSource> Sources => _index.Sources;
    public event Action? Changed;

    public BrainService(LocalStore store, ISecretStore secrets, HttpClient? http = null)
    {
        _path = Path.Combine(store.Root, "brain_v1.json");
        _secrets = secrets;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        if (!File.Exists(_path)) return;
        try { State = JsonSerializer.Deserialize<BrainState>(File.ReadAllText(_path), Json.Local) ?? new(); }
        catch (Exception e) when (e is JsonException or IOException)
        { _readable = false; Error = "Brain storage could not be read. Original data is preserved. " + e.Message; }
    }

    public bool HasKey => !string.IsNullOrWhiteSpace(_secrets.Get(SecretAccounts.Groq));

    public void Save()
    {
        if (!_readable) return;
        try { LocalStore.WriteAtomic(_path, JsonSerializer.Serialize(State, Json.Local)); }
        catch (IOException e) { Error = "Could not save Brain: " + e.Message; }
    }

    public void Rebuild(List<BrainSource> sources) { _index = new BrainIndex(sources); Changed?.Invoke(); }

    public void Clear() { State.Messages.Clear(); Save(); Changed?.Invoke(); }

    public async Task Ask(string question, string mode, string model, string style, IReadOnlyList<string> recentTitles, CancellationToken ct = default)
    {
        question = question.Trim();
        if (question.Length == 0 && BrainMode.AllowsEmptyPrompt(mode))
            question = mode == BrainMode.Recap ? "Recap what I learned this week." : "Connect the big ideas across my episodes.";
        if (Busy || !_readable || question.Length == 0) return;
        if (question.Length > 2000) { Error = "Keep your question under 2,000 characters."; Changed?.Invoke(); return; }
        var key = _secrets.Get(SecretAccounts.Groq);
        if (string.IsNullOrWhiteSpace(key)) { NeedsKey = true; Error = null; Changed?.Invoke(); return; }
        Busy = true; Error = null; NeedsKey = false;
        Changed?.Invoke();
        var prior = State.Messages.TakeLast(4).ToList();
        var contextQuery = mode switch
        {
            BrainMode.Recap => string.Join(" ", recentTitles) + " " + question,
            BrainMode.Connect => question.Length > 40 ? question : "everything across my learning " + question,
            _ => question + " " + string.Join(" ", prior.Where(m => m.Role == "user").Select(m => m.Text)),
        };
        var selected = _index.Retrieve(contextQuery);
        State.Messages.Add(new BrainMessage { Role = "user", Text = question });
        Save();
        try
        {
            var system = BrainPrompt.System(State.Goal, State.Personalization ? State.Memories : [], selected, mode)
                + "\nANSWER STRUCTURE:\n" + BrainPrompt.WritingInstruction(style);
            var messages = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = system } };
            foreach (var m in prior.Where(m => m.Text.Length > 0))
                messages.Add(new JsonObject { ["role"] = m.Role, ["content"] = m.Text.Length > 700 ? m.Text[..700] : m.Text });
            messages.Add(new JsonObject { ["role"] = "user", ["content"] = question });
            var text = await Complete(model, key, modelId =>
            {
                var body = new JsonObject
                {
                    ["model"] = modelId, ["messages"] = messages.DeepClone(), ["temperature"] = GroqTiers.Temperature(model),
                    ["max_completion_tokens"] = GroqTiers.MaxTokens(style),
                };
                foreach (var (k, v) in GroqTiers.Reasoning(modelId, GroqTiers.Effort(model))) body[k] = JsonValue.Create(v);
                return body;
            }, ct);
            var clean = BrainCitations.Sanitize(BrainReplyParser.Answer(text), selected.Count);
            State.Messages.Add(new BrainMessage { Role = "assistant", Text = clean, Sources = selected });
            Save();
        }
        catch (Exception e) when (e is ProviderException or HttpRequestException or TaskCanceledException or JsonException)
        {
            Error = e.Message;
            Save();
        }
        finally
        {
            Busy = false;
            Changed?.Invoke();
        }
    }

    private async Task<string> Complete(string tier, string key, Func<string, JsonObject> body, CancellationToken ct)
    {
        var ids = await AvailableModels(key, ct);
        var first = ids is null ? GroqTiers.Preferred(tier)[0] : GroqTiers.Pick(tier, ids);
        try { return await Chat(body(first), key, ct); }
        catch (ProviderException e) when (e.Data["retryable"] is true && ids is not null)
        {
            var others = ids.Where(i => i != first).ToHashSet();
            if (others.Count == 0) throw;
            return await Chat(body(GroqTiers.Pick(tier, others)), key, ct);
        }
    }

    private async Task<HashSet<string>?> AvailableModels(string key, CancellationToken ct)
    {
        if (_models is { } cached && cached.Key == key && Clock.Now() - cached.At < TimeSpan.FromDays(1)) return cached.Ids;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, BaseUrl + "/models");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(8));
            using var response = await _http.SendAsync(request, cts.Token);
            if (response.StatusCode != HttpStatusCode.OK) return null;
            var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(cts.Token));
            var ids = (json?["data"] as JsonArray ?? []).Where(m => (bool?)m?["active"] != false).Select(m => (string?)m?["id"]).OfType<string>().ToHashSet();
            if (ids.Count == 0) return null;
            _models = (key, ids, Clock.Now());
            return ids;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }

    private async Task<string> Chat(JsonObject body, string key, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/chat/completions")
        { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await _http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new ProviderException("Groq rejected this API key. Update it in Settings.");
        if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new ProviderException("Groq rate limit reached. Try again in a minute.");
        if (!response.IsSuccessStatusCode)
        {
            var error = new ProviderException($"Groq returned HTTP {(int)response.StatusCode}.");
            if ((int)response.StatusCode is 400 or 404) error.Data["retryable"] = true;
            throw error;
        }
        var choice = JsonNode.Parse(text)?["choices"]?[0];
        var content = (string?)choice?["message"]?["content"] ?? "";
        if (content.Trim().Length == 0) throw new ProviderException("Groq returned an empty answer. Try a faster model.");
        return (string?)choice?["finish_reason"] == "length" ? content + "\n\n*(Answer trimmed: ask me to continue.)*" : content;
    }
}
