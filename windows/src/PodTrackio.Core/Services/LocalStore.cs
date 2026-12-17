using System.Text.Json;
using PodTrackio.Core.Models;

namespace PodTrackio.Core.Services;

/// <summary>
/// Port of Helpers/DataManager.swift. Same file names, in %LOCALAPPDATA%\PodTrackio. Writes are atomic
/// (temp file + replace). An unreadable podcasts.json is never overwritten.
/// </summary>
public sealed class LocalStore
{
    public string Root { get; }
    private bool _unreadablePodcastLibrary;
    private readonly HashSet<string> _unreadableHabitFiles = [];
    public string? HabitPersistenceError { get; private set; }
    private readonly JsonSerializerOptions _quirkyOptions;

    public LocalStore(string? root = null)
    {
        Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PodTrackio");
        Directory.CreateDirectory(Root);
        _quirkyOptions = new JsonSerializerOptions(Json.Local);
        _quirkyOptions.Converters.Add(new SwiftKeyedArrayConverter<List<QuirkyChatMessage>>());
    }

    private string P(string name) => Path.Combine(Root, name);
    public string TranscriptsDirectory => Directory.CreateDirectory(P("Transcripts")).FullName;
    public string MediaDirectory => Directory.CreateDirectory(P("Media")).FullName;

    public static void WriteAtomic(string path, string contents)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, contents);
        if (File.Exists(path)) File.Replace(temp, path, null, ignoreMetadataErrors: true);
        else File.Move(temp, path);
    }

    private void Save<T>(T value, string name, JsonSerializerOptions? options = null)
    {
        try { WriteAtomic(P(name), JsonSerializer.Serialize(value, options ?? Json.Local)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { System.Diagnostics.Debug.WriteLine($"Failed to save {name}: {e.Message}"); }
    }

    private T? Load<T>(string name, JsonSerializerOptions? options = null) where T : class
    {
        var path = P(name);
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path), options ?? Json.Local); }
        catch (Exception e) when (e is JsonException or IOException) { System.Diagnostics.Debug.WriteLine($"Failed to load {name}: {e.Message}"); return null; }
    }

    // Podcasts
    public void SavePodcasts(List<Podcast> podcasts)
    {
        if (_unreadablePodcastLibrary) return; // refuse to overwrite an unreadable library
        Save(podcasts, "podcasts.json");
    }

    public List<Podcast> LoadPodcasts()
    {
        var path = P("podcasts.json");
        if (!File.Exists(path)) { _unreadablePodcastLibrary = false; return []; }
        try
        {
            var value = JsonSerializer.Deserialize<List<Podcast>>(File.ReadAllText(path), Json.Local) ?? [];
            _unreadablePodcastLibrary = false;
            return value;
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            _unreadablePodcastLibrary = true;
            return [];
        }
    }

    public bool HasUnreadablePodcastLibrary => _unreadablePodcastLibrary;

    public void SaveWatchProofs(Dictionary<string, WatchProof> value) => Save(value, "watch_proofs.json");
    public Dictionary<string, WatchProof> LoadWatchProofs() => Load<Dictionary<string, WatchProof>>("watch_proofs.json") ?? [];

    public void SaveStats(UserStats stats) => Save(stats, "user_stats.json");
    public UserStats LoadStats() => Load<UserStats>("user_stats.json") ?? new UserStats();

    public void SaveAchievements(List<Achievement> value) => Save(value, "achievements.json");
    public List<Achievement> LoadAchievements()
    {
        var saved = Load<List<Achievement>>("achievements.json");
        if (saved is null) return Achievement.All();
        var ids = saved.Select(a => a.Id).ToHashSet();
        saved.AddRange(Achievement.All().Where(a => !ids.Contains(a.Id)));
        return saved;
    }

    public void SaveCategories(List<LearningCategory> value) => Save(value, "categories.json");
    public List<LearningCategory> LoadCategories()
    {
        var stored = Load<List<LearningCategory>>("categories.json") ?? [];
        if (stored.Count == 0) return LearningCategory.Defaults();
        var ids = stored.Select(c => c.Id).ToHashSet();
        return stored.Concat(LearningCategory.Defaults().Where(d => !ids.Contains(d.Id))).OrderBy(c => c.SortOrder).ToList();
    }

    public void SaveActivities(List<DailyLearningActivity> value) => Save(value, "daily_learning_activity.json");
    public List<DailyLearningActivity> LoadActivities() => Load<List<DailyLearningActivity>>("daily_learning_activity.json") ?? [];

    public void SaveSummaries(List<PodcastSummary> value) => Save(value, "podcast_summaries.json");
    public List<PodcastSummary> LoadSummaries() => Load<List<PodcastSummary>>("podcast_summaries.json") ?? [];

    private static string HabitLoopName(string? owner) =>
        "habit_loop_v1" + (Guid.TryParse(owner, out var id) ? "_" + id.ToString("D").ToUpperInvariant() : "") + ".json";

    public void SaveHabitLoop(HabitLoop loop)
    {
        var name = HabitLoopName(loop.OwnerID);
        if (_unreadableHabitFiles.Contains(name)) return;
        try { WriteAtomic(P(name), JsonSerializer.Serialize(loop, Json.Local)); }
        catch (IOException e) { HabitPersistenceError = "Habit progress could not be saved: " + e.Message; }
    }

    /// Loads the owner's loop; a guest loop is claimed by the first signed-in owner (renamed, not deleted).
    public HabitLoop? LoadHabitLoop(string? owner)
    {
        var name = HabitLoopName(owner);
        var guest = HabitLoopName(null);
        var source = File.Exists(P(name)) ? name : owner is not null ? guest : name;
        if (!File.Exists(P(source))) return null;
        try
        {
            var loop = JsonSerializer.Deserialize<HabitLoop>(File.ReadAllText(P(source)), Json.Local)!;
            if (loop.OwnerID is not null && !string.Equals(loop.OwnerID, owner, StringComparison.OrdinalIgnoreCase)) return null;
            if (owner is not null && source == guest)
            {
                loop.OwnerID = owner;
                WriteAtomic(P(name), JsonSerializer.Serialize(loop, Json.Local));
                File.Move(P(guest), P(guest) + ".claimed-" + Guid.NewGuid().ToString("D").ToUpperInvariant());
            }
            return loop;
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            _unreadableHabitFiles.Add(source);
            HabitPersistenceError = "Habit progress could not be read. The original file was preserved: " + e.Message;
            return null;
        }
    }

    public void SaveHabitSettings(HabitSettings value) => Save(value, "habit_settings.json");
    public HabitSettings LoadHabitSettings() => Load<HabitSettings>("habit_settings.json") ?? new HabitSettings();

    public void SaveNotificationPreferences(NotificationPreferences value) => Save(value, "notification_preferences.json");
    public NotificationPreferences LoadNotificationPreferences() => Load<NotificationPreferences>("notification_preferences.json") ?? new NotificationPreferences();

    public void SaveFocusCommitments(List<FocusCommitment> value) => Save(value, "focus_commitments.json");
    public List<FocusCommitment> LoadFocusCommitments() => Load<List<FocusCommitment>>("focus_commitments.json") ?? [];

    public void SaveCollections(List<PodcastCollection> value) => Save(value, "podcast_collections.json");
    public List<PodcastCollection> LoadCollections() => Load<List<PodcastCollection>>("podcast_collections.json") ?? [];

    public void SaveDownloadRecords(List<DownloadRecord> value) => Save(value, "download_records.json");
    public List<DownloadRecord> LoadDownloadRecords() => Load<List<DownloadRecord>>("download_records.json") ?? [];

    public void SaveDownloadSettings(DownloadSettings value) => Save(value, "download_settings.json");
    public DownloadSettings LoadDownloadSettings() => Load<DownloadSettings>("download_settings.json") ?? new DownloadSettings();

    public void SaveQuirkyConversations(Dictionary<Guid, List<QuirkyChatMessage>> value) => Save(value, "quirky_conversations.json", _quirkyOptions);
    public Dictionary<Guid, List<QuirkyChatMessage>> LoadQuirkyConversations() =>
        Load<Dictionary<Guid, List<QuirkyChatMessage>>>("quirky_conversations.json", _quirkyOptions) ?? [];

    /// Windows-only preferences (theme, launch at login, AI model choice). Kept apart from the macOS file set.
    public void SavePreferences(WindowsPreferences value) => Save(value, "windows_preferences.json");
    public WindowsPreferences LoadPreferences() => Load<WindowsPreferences>("windows_preferences.json") ?? new WindowsPreferences();

    public void SaveTranscript(TranscriptDocument transcript)
    {
        try { WriteAtomic(Path.Combine(TranscriptsDirectory, transcript.PodcastID.ToString("D").ToUpperInvariant() + ".json"), JsonSerializer.Serialize(transcript, Json.Local)); }
        catch (IOException) { }
    }

    public TranscriptDocument? LoadTranscript(Guid podcastId)
    {
        var path = Path.Combine(TranscriptsDirectory, podcastId.ToString("D").ToUpperInvariant() + ".json");
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<TranscriptDocument>(File.ReadAllText(path), Json.Local); }
        catch (Exception e) when (e is JsonException or IOException) { return null; }
    }

    public void ResetAllData()
    {
        foreach (var name in new[] { "podcasts.json", "user_stats.json", "achievements.json", "categories.json", "daily_learning_activity.json",
                     "podcast_summaries.json", "habit_settings.json", "notification_preferences.json", "focus_commitments.json",
                     "podcast_collections.json", "download_records.json", "download_settings.json", "quirky_conversations.json" })
            try { File.Delete(P(name)); } catch (IOException) { }
        try { Directory.Delete(P("Media"), true); } catch (IOException) { }
    }
}

public sealed class WindowsPreferences
{
    [System.Text.Json.Serialization.JsonPropertyName("theme")] public string Theme { get; set; } = "system";
    [System.Text.Json.Serialization.JsonPropertyName("launchAtLogin")] public bool LaunchAtLogin { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("quirkyModel")] public string QuirkyModel { get; set; } = Models.QuirkyModel.Balanced;
    [System.Text.Json.Serialization.JsonPropertyName("quirkyStyle")] public string QuirkyStyle { get; set; } = Models.QuirkyAnswerStyle.Medium;
    [System.Text.Json.Serialization.JsonPropertyName("focusMinutes")] public int FocusMinutes { get; set; } = 25;
    [System.Text.Json.Serialization.JsonPropertyName("deviceID")] public string DeviceID { get; set; } = Guid.NewGuid().ToString("D").ToUpperInvariant();
    [System.Text.Json.Serialization.JsonPropertyName("pendingSummary")] public string? PendingSummaryJson { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("appliedTeamGoal")] public Guid? AppliedTeamGoal { get; set; }
}
