using System.Text.Json.Serialization;

namespace PodTrackio.Core.Models;

/// <summary>How an episode was really watched. Synced to watch_proofs; readable by the owner and their manager.</summary>
public sealed class WatchProof
{
    public const double SliceSeconds = 10;

    [JsonPropertyName("youtube_video_id")] public string YoutubeVideoId { get; set; } = "";
    [JsonPropertyName("podcast_id")] public Guid? PodcastId { get; set; }
    [JsonPropertyName("duration_seconds")] public double DurationSeconds { get; set; }
    [JsonPropertyName("watched_slices")] public string WatchedSlices { get; set; } = "";
    [JsonPropertyName("real_seconds")] public double RealSeconds { get; set; }
    [JsonPropertyName("seek_count")] public int SeekCount { get; set; }
    [JsonPropertyName("skipped_seconds")] public double SkippedSeconds { get; set; }
    [JsonPropertyName("fast_seconds")] public double FastSeconds { get; set; }
    [JsonPropertyName("max_rate")] public double MaxRate { get; set; } = 1;
    [JsonPropertyName("background_seconds")] public double BackgroundSeconds { get; set; }
    [JsonPropertyName("muted_seconds")] public double MutedSeconds { get; set; }
    [JsonPropertyName("idle_seconds")] public double IdleSeconds { get; set; }
    [JsonPropertyName("manual_completed_at")] public DateTimeOffset? ManualCompletedAt { get; set; }
    [JsonPropertyName("manual_completed_percent")] public double? ManualCompletedPercent { get; set; }
    [JsonPropertyName("updated_at")] public DateTimeOffset UpdatedAt { get; set; }

    public void SetDuration(double duration)
    {
        if (!double.IsFinite(duration) || duration <= 0) return;
        DurationSeconds = duration;
        var count = (int)Math.Min(60480, Math.Ceiling(duration / SliceSeconds));
        if (WatchedSlices.Length < count) WatchedSlices = WatchedSlices.PadRight(count, '0');
        else if (WatchedSlices.Length > count) WatchedSlices = WatchedSlices[..count];
    }

    public void MarkWatched(double from, double to)
    {
        if (WatchedSlices.Length == 0) return;
        var a = (int)Math.Max(0, Math.Floor(Math.Min(from, to) / SliceSeconds));
        var b = (int)Math.Min(WatchedSlices.Length - 1, Math.Floor(Math.Max(from, to) / SliceSeconds));
        if (a > b) return;
        var chars = WatchedSlices.ToCharArray();
        for (var i = a; i <= b; i++) chars[i] = '1';
        WatchedSlices = new string(chars);
    }

    [JsonIgnore]
    public double WatchedPercent => WatchedSlices.Length == 0 ? 0 : 100.0 * WatchedSlices.Count(c => c == '1') / WatchedSlices.Length;

    public WatchProof Clone() => (WatchProof)MemberwiseClone();
}

/// <summary>What the app knows about the viewer at a sample: window not in front, muted, or no input for 10 minutes.</summary>
public readonly record struct WatchContext(bool Background, bool Muted, bool Idle);

/// <summary>Turns ~1 s player position samples into a WatchProof. Never blocks skipping or completing.</summary>
public sealed class WatchProofRecorder
{
    private double? _lastPosition;
    private double? _lastTime;

    public void Reset() { _lastPosition = null; _lastTime = null; }
    public void Begin(double position, double uptime) { _lastPosition = position; _lastTime = uptime; }

    public void Sample(WatchProof proof, double position, bool playing, double uptime, WatchContext context)
    {
        var previous = _lastPosition; var time = _lastTime;
        _lastPosition = position; _lastTime = uptime;
        if (!double.IsFinite(position) || previous is null || time is null) return;
        var elapsed = uptime - time.Value;
        var advance = position - previous.Value;
        if (elapsed <= 0 || elapsed > 10) { if (Math.Abs(advance) > 2) Seek(proof, advance); return; }
        if (!playing) { if (Math.Abs(advance) > 2) Seek(proof, advance); return; }
        if (advance > elapsed * 4 + 0.25 || advance < -1) { Seek(proof, advance); return; }
        if (advance <= 0) return;
        var rate = advance / elapsed;
        proof.MaxRate = Math.Max(proof.MaxRate, Math.Round(rate, 2));
        if (rate > 1.6) proof.FastSeconds += elapsed;
        else proof.MarkWatched(previous.Value, position);
        proof.RealSeconds += elapsed;
        if (context.Background) proof.BackgroundSeconds += elapsed;
        if (context.Muted) proof.MutedSeconds += elapsed;
        if (context.Idle) proof.IdleSeconds += elapsed;
        proof.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private static void Seek(WatchProof proof, double advance)
    {
        proof.SeekCount++;
        if (advance > 0) proof.SkippedSeconds += advance;
        proof.UpdatedAt = DateTimeOffset.UtcNow;
    }
}
