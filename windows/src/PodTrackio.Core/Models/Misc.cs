using System.Text.Json;
using System.Text.Json.Serialization;

namespace PodTrackio.Core.Models;

/// <summary>DownloadQuality raw values (480/720/1080), encoded as numbers like Swift.</summary>
public enum DownloadQuality { Saver480 = 480, Standard720 = 720, High1080 = 1080 }

public static class DownloadQualityExtensions
{
    public static string Title(this DownloadQuality q) => q switch
    {
        DownloadQuality.Saver480 => "480p Saver", DownloadQuality.Standard720 => "720p Standard", _ => "1080p High",
    };

    public static string FormatSelector(this DownloadQuality q)
    {
        var h = (int)q;
        return $"bestvideo[height<={h}][ext=mp4][vcodec^=avc1]+bestaudio[ext=m4a]/best[height<={h}][ext=mp4]/18";
    }
}

public sealed class DownloadSettings
{
    public const long StorageLimitBytes = 8L * 1024 * 1024 * 1024;
    [JsonPropertyName("quality")] public DownloadQuality Quality { get; set; } = DownloadQuality.High1080;
    [JsonPropertyName("maximumStorageBytes")] public long MaximumStorageBytes { get; set; } = StorageLimitBytes;
}

/// <summary>Swift enum with associated values: {"untilCompleted":{}}, {"automatic":{"expiresAt":…}}, {"manual":{}}.</summary>
[JsonConverter(typeof(DownloadRetentionConverter))]
public sealed record DownloadRetention(string Kind, DateTimeOffset? ExpiresAt = null)
{
    public static DownloadRetention UntilCompleted => new("untilCompleted");
    public static DownloadRetention Manual => new("manual");
    public static DownloadRetention Automatic(DateTimeOffset expiresAt) => new("automatic", expiresAt);
    public DateTimeOffset? ExpirationDate => Kind == "automatic" ? ExpiresAt : null;
}

public sealed class DownloadRetentionConverter : JsonConverter<DownloadRetention>
{
    public override DownloadRetention Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var property = doc.RootElement.EnumerateObject().First();
        DateTimeOffset? expires = property.Value.ValueKind == JsonValueKind.Object && property.Value.TryGetProperty("expiresAt", out var e)
            ? SwiftDateConverter.Parse(e.GetString()!) : null;
        return new DownloadRetention(property.Name, expires);
    }

    public override void Write(Utf8JsonWriter writer, DownloadRetention value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WritePropertyName(value.Kind);
        writer.WriteStartObject();
        if (value.Kind == "automatic" && value.ExpiresAt is { } date) writer.WriteString("expiresAt", SwiftDateConverter.Format(date));
        writer.WriteEndObject();
        writer.WriteEndObject();
    }
}

public sealed class DownloadRecord
{
    [JsonPropertyName("videoID")] public string VideoID { get; set; } = "";
    [JsonPropertyName("fileName")] public string FileName { get; set; } = "";
    [JsonPropertyName("byteCount")] public long ByteCount { get; set; }
    [JsonPropertyName("resolutionHeight")] public int? ResolutionHeight { get; set; }
    [JsonPropertyName("downloadedAt")] public DateTimeOffset DownloadedAt { get; set; }
    [JsonPropertyName("retention")] public DownloadRetention Retention { get; set; } = DownloadRetention.UntilCompleted;
}

public sealed class NotificationPreferences
{
    public sealed class TimeOfDay
    {
        public TimeOfDay() { }
        public TimeOfDay(int hour, int minute) { Hour = hour; Minute = minute; }
        [JsonPropertyName("hour")] public int Hour { get; set; }
        [JsonPropertyName("minute")] public int Minute { get; set; }
        [JsonIgnore] public TimeSpan AsTimeSpan => new(Hour, Minute, 0);
    }

    [JsonPropertyName("isEnabled")] public bool IsEnabled { get; set; } = true;
    [JsonPropertyName("morning")] public TimeOfDay Morning { get; set; } = new(9, 0);
    [JsonPropertyName("afternoon")] public TimeOfDay Afternoon { get; set; } = new(14, 0);
    [JsonPropertyName("evening")] public TimeOfDay Evening { get; set; } = new(20, 0);
    /// Swift Calendar weekdays: 1 = Sunday … 7 = Saturday.
    [JsonPropertyName("enabledWeekdays")] public HashSet<int> EnabledWeekdays { get; set; } = [1, 2, 3, 4, 5, 6, 7];
    [JsonPropertyName("quietHoursEnabled")] public bool QuietHoursEnabled { get; set; } = true;
    [JsonPropertyName("quietHoursStart")] public TimeOfDay QuietHoursStart { get; set; } = new(22, 0);
    [JsonPropertyName("quietHoursEnd")] public TimeOfDay QuietHoursEnd { get; set; } = new(8, 0);

    public bool IsQuiet(TimeSpan time)
    {
        if (!QuietHoursEnabled) return false;
        var start = QuietHoursStart.AsTimeSpan; var end = QuietHoursEnd.AsTimeSpan;
        return start <= end ? time >= start && time < end : time >= start || time < end;
    }
}

/// <summary>DistractionCue raw values.</summary>
public static class DistractionCue
{
    public static readonly string[] RescueChoices = ["scrolling", "streaming", "anime", "gaming", "other"];
    public static string Title(string cue) => cue switch
    {
        "scrolling" => "Scrolling", "streaming" => "OTT / Streaming", "anime" => "Anime", "gaming" => "Gaming",
        "other" => "Something else", "notification" => "Notification", "today" => "Today", "momentum" => "Keep going", _ => cue,
    };
}

/// <summary>Port of Models/FocusCommitment.swift.</summary>
public sealed class FocusCommitment
{
    [JsonPropertyName("id")] public Guid Id { get; set; } = Guid.NewGuid();
    [JsonPropertyName("podcastID")] public Guid PodcastID { get; set; }
    [JsonPropertyName("cue")] public string Cue { get; set; } = "today";
    [JsonPropertyName("targetSeconds")] public double TargetSeconds { get; set; }
    [JsonPropertyName("watchedSeconds")] public double WatchedSeconds { get; set; }
    [JsonPropertyName("createdAt")] public DateTimeOffset CreatedAt { get; set; } = Clock.Now();
    [JsonPropertyName("completedAt")] public DateTimeOffset? CompletedAt { get; set; }
    [JsonPropertyName("cancelledAt")] public DateTimeOffset? CancelledAt { get; set; }

    [JsonIgnore] public bool IsActive => CompletedAt is null && CancelledAt is null;
    [JsonIgnore] public double RemainingSeconds => Math.Max(0, TargetSeconds - WatchedSeconds);
    [JsonIgnore] public double Progress => Math.Min(WatchedSeconds / Math.Max(TargetSeconds, 1), 1);

    /// Returns true only on the transition from active to completed.
    public bool RecordWatched(double seconds, DateTimeOffset now)
    {
        if (!IsActive || !double.IsFinite(seconds) || seconds <= 0) return false;
        WatchedSeconds = Math.Min(WatchedSeconds + seconds, TargetSeconds);
        if (WatchedSeconds < TargetSeconds) return false;
        CompletedAt = now;
        return true;
    }

    public void Cancel(DateTimeOffset now) { if (IsActive) CancelledAt = now; }
}

/// <summary>Port of FocusDayState.swift (the daily focus goal, used here for the in-app focus timer).</summary>
public sealed class FocusDayState
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("blocks")] public int Blocks { get; set; } = 3;
    [JsonPropertyName("day")] public string Day { get; set; } = LearningCalendar.DateKey(Clock.Now());
    [JsonPropertyName("creditedSeconds")] public double CreditedSeconds { get; set; }
    [JsonPropertyName("selectedBundleIDs")] public List<string> SelectedBundleIDs { get; set; } = [];
    [JsonPropertyName("selectedNames")] public List<string> SelectedNames { get; set; } = [];
    [JsonPropertyName("targetSeconds")] public double? TargetSeconds { get; set; }
    [JsonPropertyName("remoteSeconds")] public double? RemoteSeconds { get; set; }
    [JsonPropertyName("ownerID")] public string? OwnerID { get; set; }

    [JsonIgnore] public double DailyTargetSeconds => TargetSeconds ?? Blocks * 300;
    public double RemainingSeconds(DateTimeOffset now) =>
        Math.Max(0, DailyTargetSeconds - (Day == LearningCalendar.DateKey(now) ? CreditedSeconds : 0));
}

/// <summary>QuirkyModel raw values and metadata (GroqClient.swift).</summary>
public static class QuirkyModel
{
    public const string Deep = "deep", Balanced = "balanced", Instant = "instant";
    public static readonly string[] All = [Deep, Balanced, Instant];
    public static string Title(string m) => m switch { Deep => "Deep", Balanced => "Balanced", _ => "Instant" };
    public static string Detail(string m) => m switch
    {
        Deep => "Hard problems · GPT-OSS 120B", Balanced => "Thoughtful everyday help · Qwen3 32B", _ => "Quick answers · GPT-OSS 20B",
    };
}

public static class QuirkyAnswerStyle
{
    public const string Concise = "concise", Medium = "medium", Detailed = "detailed";
    public static readonly string[] All = [Concise, Medium, Detailed];
    public static string Title(string s) => char.ToUpperInvariant(s[0]) + s[1..];
}

public sealed class QuirkyTurn
{
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("content")] public string Content { get; set; } = "";
}

/// <summary>QuirkyRequest: the routed chat payload (`p_chat`).</summary>
public sealed class QuirkyRequest
{
    [JsonPropertyName("id")] public Guid Id { get; set; } = Guid.NewGuid();
    [JsonPropertyName("question")] public string Question { get; set; } = "";
    [JsonPropertyName("history")] public List<QuirkyTurn> History { get; set; } = [];
    [JsonPropertyName("model")] public string Model { get; set; } = QuirkyModel.Balanced;
    [JsonPropertyName("style")] public string Style { get; set; } = QuirkyAnswerStyle.Medium;

    /// Mirrors QuirkyRequest.init validation and QuirkyContext.recentHistory (last 3 user/assistant turns, 600 chars each).
    public static QuirkyRequest Create(string question, IEnumerable<(string Role, string Content)> history, string model, string style)
    {
        var q = question.Trim();
        if (q.Length == 0 || System.Text.Encoding.UTF8.GetByteCount(q) > 4000) throw new InvalidOperationException("Ask a question under 4,000 bytes.");
        var turns = history.Where(h => h.Role is "user" or "assistant").TakeLast(3)
            .Select(h => new QuirkyTurn { Role = h.Role, Content = h.Content.Length > 600 ? h.Content[..600] : h.Content }).ToList();
        return new QuirkyRequest { Question = q, History = turns, Model = model, Style = style };
    }
}

public sealed class QuirkyReply
{
    [JsonPropertyName("id")] public Guid Id { get; set; }
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("source")] public string Source { get; set; } = "";
}

public sealed class QuirkyChatMessage
{
    [JsonPropertyName("id")] public Guid Id { get; set; } = Guid.NewGuid();
    [JsonPropertyName("role")] public string Role { get; set; } = "user";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("source")] public string? Source { get; set; }
    [JsonPropertyName("answerStyle")] public string? AnswerStyle { get; set; }
}

/// <summary>
/// Swift encodes a dictionary with non-String keys ([UUID: [QuirkyChatMessage]]) as a flat array
/// [key, value, key, value, …]. This converter reads and writes that exact shape.
/// </summary>
public sealed class SwiftKeyedArrayConverter<TValue> : JsonConverter<Dictionary<Guid, TValue>>
{
    public override Dictionary<Guid, TValue> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var result = new Dictionary<Guid, TValue>();
        using var doc = JsonDocument.ParseValue(ref reader);
        if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in doc.RootElement.EnumerateObject())
                result[Guid.Parse(p.Name)] = p.Value.Deserialize<TValue>(options)!;
            return result;
        }
        var items = doc.RootElement.EnumerateArray().ToList();
        for (var i = 0; i + 1 < items.Count; i += 2)
            result[Guid.Parse(items[i].GetString()!)] = items[i + 1].Deserialize<TValue>(options)!;
        return result;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<Guid, TValue> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var (key, item) in value)
        {
            writer.WriteStringValue(key.ToString("D").ToUpperInvariant());
            JsonSerializer.Serialize(writer, item, options);
        }
        writer.WriteEndArray();
    }
}
