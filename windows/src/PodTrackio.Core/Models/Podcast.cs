using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PodTrackio.Core.Models;

/// <summary>Port of Models/Podcast.swift. Keys are the Swift CodingKeys.</summary>
public sealed class Podcast
{
    [JsonPropertyName("id")] public Guid Id { get; set; } = Guid.NewGuid();
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("youtubeVideoId")] public string YoutubeVideoId { get; set; } = "";
    [JsonPropertyName("thumbnailURL")] public string? ThumbnailURL { get; set; }
    [JsonPropertyName("dateAdded")] public DateTimeOffset DateAdded { get; set; } = Clock.Now();
    [JsonPropertyName("notes")] public string Notes { get; set; } = "";
    [JsonPropertyName("totalWatchedSeconds")] public double TotalWatchedSeconds { get; set; }
    [JsonPropertyName("lastWatchedDate")] public DateTimeOffset? LastWatchedDate { get; set; }
    [JsonPropertyName("lastPlaybackPosition")] public double LastPlaybackPosition { get; set; }
    [JsonPropertyName("isCompleted")] public bool IsCompleted { get; set; }
    [JsonPropertyName("completedAt")] public DateTimeOffset? CompletedAt { get; set; }
    [JsonPropertyName("scheduledAt")] public DateTimeOffset? ScheduledAt { get; set; }
    [JsonPropertyName("collectionIDs")] public List<Guid> CollectionIDs { get; set; } = [];
    private string? _categoryID;
    /// Stored ID, else the legacy "category" name mapped to a default ID, else "general" (Podcast.init(from:)).
    [JsonPropertyName("categoryID")]
    public string CategoryID
    {
        get => !string.IsNullOrEmpty(_categoryID) ? _categoryID : _legacyCategory is { } name ? LearningCategory.StableID(name) : LearningCategory.GeneralID;
        set => _categoryID = value;
    }
    private string? _legacyCategory;
    /// Legacy key: read only, never written (the Swift encoder omits it).
    [JsonPropertyName("category")] public string? LegacyCategory { private get => _legacyCategory; set => _legacyCategory = value; }
    [JsonPropertyName("duration")] public double? Duration { get; set; }

    [JsonIgnore] public bool HasProgress => LastPlaybackPosition > 0 && !IsCompleted;
    [JsonIgnore] public double ProgressPercentage => Duration is > 0 ? Math.Min(LastPlaybackPosition / Duration.Value, 1.0) : 0;

    [JsonIgnore]
    public string FormattedWatchTime
    {
        get
        {
            var total = (int)TotalWatchedSeconds;
            var hours = total / 3600; var minutes = total % 3600 / 60;
            return hours > 0 ? $"{hours}h {minutes}m" : $"{minutes}m";
        }
    }

    public Podcast Clone() => (Podcast)MemberwiseClone() is var copy ? Fix(copy) : this;
    private static Podcast Fix(Podcast copy) { copy.CollectionIDs = [.. copy.CollectionIDs]; return copy; }

    /// Extract a YouTube video ID from the URL formats the macOS app accepts.
    public static string? ExtractVideoId(string url)
    {
        if (url.Contains("youtu.be/"))
        {
            var parts = url.Split("youtu.be/");
            if (parts.Length > 1) return parts[1].Split('?')[0].Split('&')[0];
        }
        if (url.Contains("youtube.com"))
        {
            var match = Regex.Match(url, @"[?&]v=([^&#]+)");
            if (match.Success) return Uri.UnescapeDataString(match.Groups[1].Value);
        }
        if (url.Contains("youtube.com/embed/"))
        {
            var parts = url.Split("/embed/");
            if (parts.Length > 1) return parts[1].Split('?')[0];
        }
        if (url.Length == 11 && !url.Contains('/') && !url.Contains('.')) return url;
        return null;
    }

    /// Podcast.mergedForSync: the copy with the newer (lastWatchedDate ?? dateAdded) wins; ties keep local.
    public static Podcast MergedForSync(Podcast local, Podcast remote)
    {
        var localTimestamp = local.LastWatchedDate ?? local.DateAdded;
        var remoteTimestamp = remote.LastWatchedDate ?? remote.DateAdded;
        return remoteTimestamp > localTimestamp ? remote : local;
    }

}
