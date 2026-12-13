using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PodTrackio.Core.Models;

namespace PodTrackio.Core.Services;

public enum DownloadPhase { NotDownloaded, Queued, Downloading, Downloaded, Failed }

public sealed record DownloadState(DownloadPhase Phase, DownloadRecord? Record = null, string? Error = null, long PartialBytes = 0)
{
    public string Label => Phase switch
    {
        DownloadPhase.Queued => "Queued",
        DownloadPhase.Downloading => "Downloading",
        DownloadPhase.Downloaded when Record?.Retention.ExpirationDate is { } d => $"Expires {d.LocalDateTime:d MMM yyyy}",
        DownloadPhase.Downloaded => "Downloaded",
        DownloadPhase.Failed => "Failed",
        _ => "Not Downloaded",
    };
}

/// <summary>Locates the bundled yt-dlp.exe and an optional ffmpeg.</summary>
public sealed class MediaTools(string? ytDlpPath, string? ffmpegPath)
{
    public string? YtDlp { get; } = ytDlpPath is not null && File.Exists(ytDlpPath) ? ytDlpPath : FindOnPath(OperatingSystem.IsWindows() ? "yt-dlp.exe" : "yt-dlp");
    public string? Ffmpeg { get; } = ffmpegPath is not null && File.Exists(ffmpegPath) ? ffmpegPath : FindOnPath(OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");

    private static string? FindOnPath(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(dir => { try { return Path.Combine(dir, name); } catch (ArgumentException) { return null; } })
            .FirstOrDefault(p => p is not null && File.Exists(p));

    public async Task<(int Code, string Output, string Error)> Run(IEnumerable<string> arguments, CancellationToken ct)
    {
        if (YtDlp is null) throw new ProviderException("yt-dlp is missing from this PodTrackio build.");
        var info = new ProcessStartInfo(YtDlp) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in arguments) info.ArgumentList.Add(a);
        using var process = Process.Start(info) ?? throw new ProviderException("yt-dlp could not start.");
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var error = process.StandardError.ReadToEndAsync(ct);
        try { await process.WaitForExitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { try { process.Kill(true); } catch (InvalidOperationException) { } throw; }
        return (process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
    }
}

/// <summary>
/// Port of LocalMediaStore.swift: one download at a time, 480/720/1080p, 8 GB cap that never evicts
/// unfinished episodes, completed episodes expire seven days after completion.
/// </summary>
public sealed class MediaStore
{
    private readonly LocalStore _store;
    private readonly MediaTools _tools;
    private readonly Dictionary<string, DownloadRecord> _records;
    private readonly Dictionary<string, DownloadState> _transient = [];
    private readonly Queue<(string VideoId, DownloadQuality Quality, DownloadRetention Retention)> _queue = new();
    private readonly Dictionary<string, List<TaskCompletionSource<string>>> _waiters = [];
    private string? _active;
    private CancellationTokenSource? _activeCts;
    private readonly object _gate = new();

    public DownloadSettings Settings { get; private set; }
    public event Action? Changed;

    public MediaStore(LocalStore store, MediaTools tools)
    {
        _store = store; _tools = tools;
        Settings = store.LoadDownloadSettings();
        _records = store.LoadDownloadRecords().GroupBy(r => r.VideoID).ToDictionary(g => g.Key, g => g.Last());
        RepairRecordsFromDisk();
    }

    public MediaTools Tools => _tools;
    public string Root => _store.MediaDirectory;
    public IReadOnlyCollection<DownloadRecord> Records { get { lock (_gate) return _records.Values.ToList(); } }
    public long UsedBytes { get { lock (_gate) return _records.Values.Sum(r => r.ByteCount); } }
    public long RemainingBytes => Math.Max(0, Math.Min(Settings.MaximumStorageBytes, DownloadSettings.StorageLimitBytes) - UsedBytes);
    public IReadOnlyList<string> QueuedVideoIds { get { lock (_gate) return [.. _queue.Select(q => q.VideoId)]; } }

    public void SetQuality(DownloadQuality quality)
    {
        Settings.Quality = quality;
        _store.SaveDownloadSettings(Settings);
        Changed?.Invoke();
    }

    public DownloadState State(string videoId)
    {
        lock (_gate)
        {
            if (_transient.TryGetValue(videoId, out var t))
                return t.Phase == DownloadPhase.Downloading ? t with { PartialBytes = PartialBytes(videoId) } : t;
            return _records.TryGetValue(videoId, out var r) ? new DownloadState(DownloadPhase.Downloaded, r) : new DownloadState(DownloadPhase.NotDownloaded);
        }
    }

    public string? PlayablePath(string videoId)
    {
        lock (_gate)
        {
            if (!_records.TryGetValue(videoId, out var r)) return null;
            var path = Path.Combine(Root, r.FileName);
            return File.Exists(path) ? path : null;
        }
    }

    public static bool IsValidVideoId(string id) => Regex.IsMatch(id, "^[A-Za-z0-9_-]{11}$");
    public static DownloadRetention RetentionForNewDownload(DateTimeOffset? completedAt) =>
        completedAt is null ? DownloadRetention.UntilCompleted : DownloadRetention.Manual;

    public Task<string> Download(string videoId, DateTimeOffset? completedAt)
    {
        if (!IsValidVideoId(videoId)) return Task.FromException<string>(new ProviderException("This episode has an invalid video ID."));
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (PlayablePath(videoId) is { } existing) return Task.FromResult(existing);
            if (!_waiters.TryGetValue(videoId, out var list)) _waiters[videoId] = list = [];
            list.Add(tcs);
            if (_active != videoId && _queue.All(q => q.VideoId != videoId))
            {
                _queue.Enqueue((videoId, Settings.Quality, RetentionForNewDownload(completedAt)));
                _transient[videoId] = new DownloadState(DownloadPhase.Queued);
            }
        }
        Changed?.Invoke();
        StartNextIfNeeded();
        return tcs.Task;
    }

    public void Cancel(string videoId)
    {
        lock (_gate)
        {
            if (_active == videoId) _activeCts?.Cancel();
            var remaining = _queue.Where(q => q.VideoId != videoId).ToList();
            _queue.Clear();
            foreach (var q in remaining) _queue.Enqueue(q);
            _transient.Remove(videoId);
        }
        Finish(videoId, null, new OperationCanceledException());
        Changed?.Invoke();
    }

    public void Delete(string videoId)
    {
        Cancel(videoId);
        lock (_gate)
        {
            if (_records.Remove(videoId, out var r)) TryDelete(Path.Combine(Root, r.FileName));
            RemoveIncompleteFiles(videoId);
            Persist();
        }
        Changed?.Invoke();
    }

    public void MarkCompleted(string videoId, DateTimeOffset completedAt)
    {
        lock (_gate)
        {
            if (!_records.TryGetValue(videoId, out var r) || r.Retention.Kind != "untilCompleted") return;
            r.Retention = DownloadRetention.Automatic(completedAt.AddDays(7));
            Persist();
        }
        Changed?.Invoke();
    }

    public void Reconcile(IEnumerable<Podcast> podcasts, DateTimeOffset migrationDate)
    {
        var list = podcasts.ToList();
        lock (_gate)
        {
            foreach (var r in _records.Values)
            {
                var matching = list.Where(p => p.YoutubeVideoId == r.VideoID).ToList();
                if (!matching.Any(p => p.IsCompleted) || r.Retention.Kind != "untilCompleted") continue;
                var completedAt = matching.Where(p => p.IsCompleted).Select(p => p.CompletedAt ?? migrationDate).Max();
                r.Retention = DownloadRetention.Automatic(completedAt.AddDays(7));
            }
            Persist();
        }
    }

    public void CleanupExpired(DateTimeOffset now)
    {
        lock (_gate)
        {
            foreach (var r in _records.Values.Where(r => r.Retention.ExpirationDate is { } d && d <= now).ToList())
            {
                TryDelete(Path.Combine(Root, r.FileName));
                _records.Remove(r.VideoID);
            }
            Persist();
        }
        Changed?.Invoke();
    }

    private void StartNextIfNeeded()
    {
        (string VideoId, DownloadQuality Quality, DownloadRetention Retention) request;
        CancellationTokenSource cts;
        lock (_gate)
        {
            if (_active is not null || _queue.Count == 0) return;
            request = _queue.Dequeue();
            _active = request.VideoId;
            _transient[request.VideoId] = new DownloadState(DownloadPhase.Downloading);
            _activeCts = cts = new CancellationTokenSource();
        }
        Changed?.Invoke();
        _ = Task.Run(async () =>
        {
            using var ticker = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
            var progress = Task.Run(async () => { while (await ticker.WaitForNextTickAsync(cts.Token).ConfigureAwait(false)) Changed?.Invoke(); });
            try
            {
                var path = await Prepare(request.VideoId, request.Quality, RemainingBytes, cts.Token).ConfigureAwait(false);
                var size = new FileInfo(path).Length;
                if (size > RemainingBytes) { TryDelete(path); throw new ProviderException("Downloads are limited to 8 GB. Delete an episode to make room."); }
                var record = new DownloadRecord
                {
                    VideoID = request.VideoId, FileName = Path.GetFileName(path), ByteCount = size,
                    ResolutionHeight = request.Quality == DownloadQuality.Saver480 ? 480 : (int)request.Quality,
                    DownloadedAt = Clock.Now(), Retention = request.Retention,
                };
                lock (_gate) { _records[request.VideoId] = record; _transient.Remove(request.VideoId); Persist(); }
                Finish(request.VideoId, path, null);
            }
            catch (Exception e)
            {
                lock (_gate)
                {
                    RemoveIncompleteFiles(request.VideoId);
                    if (e is OperationCanceledException) _transient.Remove(request.VideoId);
                    else _transient[request.VideoId] = new DownloadState(DownloadPhase.Failed, Error: e.Message);
                }
                Finish(request.VideoId, null, e);
            }
            finally
            {
                cts.Cancel();
                try { await progress.ConfigureAwait(false); } catch (OperationCanceledException) { }
                lock (_gate) { _active = null; _activeCts = null; }
                Changed?.Invoke();
                StartNextIfNeeded();
            }
        });
    }

    private async Task<string> Prepare(string videoId, DownloadQuality quality, long maximumBytes, CancellationToken ct)
    {
        if (_tools.YtDlp is null) throw new ProviderException("yt-dlp is missing from this PodTrackio build.");
        if (quality != DownloadQuality.Saver480 && _tools.Ffmpeg is null)
            throw new ProviderException("720p and 1080p downloads need ffmpeg. Install it (winget install Gyan.FFmpeg) or choose 480p Saver in Settings.");
        Directory.CreateDirectory(Root);
        var destination = Path.Combine(Root, videoId + ".mp4");
        var lastError = "The episode could not be downloaded.";
        foreach (var client in new[] { "youtube:player_client=web_embedded", null })
        {
            var args = new List<string>();
            if (client is not null) args.AddRange(["--extractor-args", client]);
            args.AddRange(["--no-playlist", "--no-warnings", "--no-progress", "--no-mtime", "--force-overwrites", "--no-continue",
                "--format", quality.FormatSelector(), "--max-filesize", maximumBytes.ToString(),
                "--merge-output-format", "mp4", "--output", destination, "--print", "after_move:filepath"]);
            if (_tools.Ffmpeg is { } ffmpeg) args.AddRange(["--ffmpeg-location", ffmpeg]);
            args.Add($"https://www.youtube.com/watch?v={videoId}");
            var (code, output, error) = await _tools.Run(args, ct).ConfigureAwait(false);
            var path = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
            if (code == 0 && path is not null && File.Exists(path) && new FileInfo(path).Length > 0) return path;
            if (code == 0 && File.Exists(destination)) return destination;
            lastError = string.IsNullOrWhiteSpace(error) ? lastError : error.Trim().Split('\n').Last();
            RemoveIncompleteFiles(videoId);
        }
        throw new ProviderException(lastError);
    }

    private void Finish(string videoId, string? path, Exception? error)
    {
        List<TaskCompletionSource<string>>? waiters;
        lock (_gate) _waiters.Remove(videoId, out waiters);
        foreach (var w in waiters ?? [])
            if (path is not null) w.TrySetResult(path); else w.TrySetException(error ?? new OperationCanceledException());
    }

    private long PartialBytes(string videoId)
    {
        try { return Directory.EnumerateFiles(Root, videoId + "*").Sum(f => new FileInfo(f).Length); }
        catch (IOException) { return 0; }
    }

    private void RemoveIncompleteFiles(string videoId)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(Root, videoId + "*"))
                if (!_records.TryGetValue(videoId, out var r) || Path.GetFileName(f) != r.FileName) TryDelete(f);
        }
        catch (IOException) { }
    }

    private void RepairRecordsFromDisk()
    {
        foreach (var r in _records.Values.ToList())
            if (!File.Exists(Path.Combine(Root, r.FileName))) _records.Remove(r.VideoID);
        foreach (var file in Directory.EnumerateFiles(Root, "*.mp4"))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            if (!IsValidVideoId(id) || _records.ContainsKey(id)) continue;
            _records[id] = new DownloadRecord { VideoID = id, FileName = Path.GetFileName(file), ByteCount = new FileInfo(file).Length, DownloadedAt = Clock.Now(), Retention = DownloadRetention.UntilCompleted };
        }
        Persist();
    }

    private void Persist() => _store.SaveDownloadRecords(_records.Values.OrderBy(r => r.VideoID, StringComparer.Ordinal).ToList());
    private static void TryDelete(string path) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
}

/// <summary>Port of PlaylistImporter.swift (yt-dlp --flat-playlist).</summary>
public sealed class PlaylistImporter(MediaTools tools)
{
    public static string? PlaylistId(string url)
    {
        var m = Regex.Match(url, @"[?&]list=([A-Za-z0-9_-]+)");
        return m.Success ? m.Groups[1].Value : null;
    }

    public async Task<PlaylistPreview> Preview(string url, CancellationToken ct)
    {
        var trimmed = url.Trim();
        var playlistId = PlaylistId(trimmed) ?? throw new ProviderException("Paste a YouTube playlist link that contains list=.");
        var (code, output, error) = await tools.Run(["--flat-playlist", "--dump-single-json", "--no-warnings", "--no-download",
            "--extractor-args", "youtube:player_client=web_safari", trimmed], ct).ConfigureAwait(false);
        if (code != 0) throw new ProviderException(string.IsNullOrWhiteSpace(error) ? "The playlist could not be loaded." : error.Trim());
        var payload = JsonNode.Parse(output);
        var unavailable = 0;
        var episodes = new List<PlaylistEpisode>();
        var entries = payload?["entries"] as JsonArray ?? [];
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            var id = (string?)e?["id"];
            var title = (string?)e?["title"];
            if (id is null || id.Length != 11 || title is null || title.Contains("private video", StringComparison.OrdinalIgnoreCase)
                || title.Contains("deleted video", StringComparison.OrdinalIgnoreCase)) { unavailable++; continue; }
            episodes.Add(new PlaylistEpisode(id, title, (string?)e?["webpage_url"] ?? (string?)e?["url"] ?? $"https://www.youtube.com/watch?v={id}",
                (string?)e?["thumbnail"] ?? $"https://img.youtube.com/vi/{id}/mqdefault.jpg", i));
        }
        if (episodes.Count == 0) throw new ProviderException("This playlist has no available episodes.");
        return new PlaylistPreview((string?)payload?["id"] ?? playlistId, (string?)payload?["title"] ?? "YouTube Playlist", trimmed, episodes, unavailable);
    }
}

/// <summary>Fetches a video title through YouTube's public oEmbed endpoint (YouTubeVideoMetadata.swift).</summary>
public static class YouTubeMetadata
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task<string?> Title(string videoId)
    {
        try
        {
            var text = await Http.GetStringAsync($"https://www.youtube.com/oembed?format=json&url=https://www.youtube.com/watch?v={videoId}").ConfigureAwait(false);
            return (string?)JsonNode.Parse(text)?["title"];
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { return null; }
    }
}
