using System.Globalization;
using System.Text.Json.Serialization;

namespace PodTrackio.Core.Models;

/// <summary>Port of Models/LearningCategory.swift.</summary>
public sealed class LearningCategory
{
    public const string GeneralID = "general";

    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString().ToLowerInvariant();
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("symbolName")] public string SymbolName { get; set; } = "book.closed.fill";
    [JsonPropertyName("colorToken")] public string ColorToken { get; set; } = "blue";
    [JsonPropertyName("sortOrder")] public int SortOrder { get; set; }
    [JsonPropertyName("createdAt")] public DateTimeOffset CreatedAt { get; set; } = Clock.Now();
    [JsonPropertyName("updatedAt")] public DateTimeOffset UpdatedAt { get; set; } = Clock.Now();

    public LearningCategory() { }
    public LearningCategory(string id, string name, string symbolName, string colorToken, int sortOrder)
    {
        Id = id; Name = name.Trim(); SymbolName = symbolName; ColorToken = colorToken; SortOrder = sortOrder;
    }

    public LearningCategory Clone() => (LearningCategory)MemberwiseClone();

    /// RGB for the SwiftUI system colors named by colorToken.
    [JsonIgnore]
    public (byte R, byte G, byte B) Rgb => ColorToken switch
    {
        "red" => (255, 59, 48), "orange" => (255, 149, 0), "yellow" => (255, 204, 0), "green" => (52, 199, 89),
        "mint" => (0, 199, 190), "teal" => (48, 176, 199), "cyan" => (50, 173, 230), "indigo" => (88, 86, 214),
        "purple" => (175, 82, 222), "pink" => (255, 45, 85), "brown" => (162, 132, 94), "gray" => (142, 142, 147),
        _ => (0, 122, 255),
    };

    public static readonly string[] ColorTokens = ["red", "orange", "yellow", "green", "mint", "teal", "cyan", "blue", "indigo", "purple", "pink", "brown", "gray"];

    public static List<LearningCategory> Defaults() =>
    [
        new("general", "General", "book.closed.fill", "gray", 0),
        new("technology", "Technology", "cpu", "blue", 1),
        new("science", "Science", "atom", "green", 2),
        new("business", "Business", "briefcase.fill", "orange", 3),
        new("self-improvement", "Self Improvement", "figure.mind.and.body", "purple", 4),
        new("history", "History", "clock.arrow.circlepath", "brown", 5),
        new("philosophy", "Philosophy", "brain.head.profile", "indigo", 6),
        new("programming", "Programming", "chevron.left.forwardslash.chevron.right", "cyan", 7),
        new("mathematics", "Mathematics", "function", "red", 8),
        new("language", "Language", "globe", "teal", 9),
        new("health", "Health", "heart.fill", "pink", 10),
        new("finance", "Finance", "chart.line.uptrend.xyaxis", "yellow", 11),
    ];

    public static string StableID(string legacyName) =>
        Defaults().FirstOrDefault(c => string.Equals(c.Name, legacyName, StringComparison.OrdinalIgnoreCase))?.Id ?? GeneralID;
}

public sealed class CategoryValidationException(string message) : Exception(message)
{
    public static CategoryValidationException EmptyName => new("Category names cannot be empty.");
    public static CategoryValidationException DuplicateName => new("A category with this name already exists.");
    public static CategoryValidationException LastCategory => new("PodTrackio needs at least one category.");
    public static CategoryValidationException ReplacementRequired => new("Choose a replacement for podcasts in this category.");
    public static CategoryValidationException NotFound => new("That category no longer exists.");
}

public static class CategoryOperations
{
    public static string ValidatedName(string name, string? excludingId, IEnumerable<LearningCategory> categories)
    {
        var value = name.Trim();
        if (value.Length == 0) throw CategoryValidationException.EmptyName;
        if (categories.Any(c => c.Id != excludingId && string.Equals(c.Name, value, StringComparison.OrdinalIgnoreCase)))
            throw CategoryValidationException.DuplicateName;
        return value;
    }

    public static void Delete(string categoryId, string? replacementId, List<LearningCategory> categories, List<Podcast> podcasts)
    {
        if (categories.Count <= 1) throw CategoryValidationException.LastCategory;
        var index = categories.FindIndex(c => c.Id == categoryId);
        if (index < 0) throw CategoryValidationException.NotFound;
        if (podcasts.Any(p => p.CategoryID == categoryId))
        {
            if (replacementId is null || replacementId == categoryId || categories.All(c => c.Id != replacementId))
                throw CategoryValidationException.ReplacementRequired;
            foreach (var p in podcasts.Where(p => p.CategoryID == categoryId)) p.CategoryID = replacementId;
        }
        categories.RemoveAt(index);
        for (var i = 0; i < categories.Count; i++) categories[i].SortOrder = i;
    }
}

/// <summary>Port of DailyLearningActivity (Models/LearningActivity.swift).</summary>
public sealed class DailyLearningActivity
{
    [JsonPropertyName("dateKey")] public string DateKey { get; set; } = "";
    [JsonPropertyName("watchedSeconds")] public double WatchedSeconds { get; set; }
    [JsonPropertyName("sessions")] public int Sessions { get; set; }
    [JsonPropertyName("goalMinutes")] public double GoalMinutes { get; set; }
    [JsonPropertyName("goalCompleted")] public bool GoalCompleted { get; set; }
    [JsonPropertyName("xpEarned")] public int XpEarned { get; set; }
    [JsonPropertyName("completedPodcastIDs")] public HashSet<Guid> CompletedPodcastIDs { get; set; } = [];
    [JsonPropertyName("xpAwardedMinutes")] public int XpAwardedMinutes { get; set; }
    [JsonPropertyName("dailyGoalXPAwarded")] public bool DailyGoalXPAwarded { get; set; }
    [JsonPropertyName("weeklyGoalXPAwarded")] public bool WeeklyGoalXPAwarded { get; set; }

    [JsonIgnore] public string Id => DateKey;
    [JsonIgnore] public bool QualifiesForStreak => WatchedSeconds >= 300;

    public DailyLearningActivity Clone()
    {
        var copy = (DailyLearningActivity)MemberwiseClone();
        copy.CompletedPodcastIDs = [.. CompletedPodcastIDs];
        return copy;
    }
}

public sealed class HabitSettings
{
    [JsonPropertyName("adaptiveBuildUpEnabled")] public bool AdaptiveBuildUpEnabled { get; set; } = true;
    [JsonPropertyName("currentDailyGoalMinutes")] public double CurrentDailyGoalMinutes { get; set; } = 5;
    [JsonPropertyName("startingDailyGoalMinutes")] public double StartingDailyGoalMinutes { get; set; } = 5;
    [JsonPropertyName("targetDailyGoalMinutes")] public double TargetDailyGoalMinutes { get; set; } = 60;
    [JsonPropertyName("buildUpStepMinutes")] public double BuildUpStepMinutes { get; set; } = 1;
    [JsonPropertyName("minimumQualifyingSessionMinutes")] public double MinimumQualifyingSessionMinutes { get; set; } = 5;
    [JsonPropertyName("lastEvaluatedWeekKey")] public string? LastEvaluatedWeekKey { get; set; }
    [JsonPropertyName("lastWeeklyGoalAwardKey")] public string? LastWeeklyGoalAwardKey { get; set; }
}

/// <summary>
/// Port of LearningCalendar. A learning day runs 03:00–03:00 local time. All DateTime values here are
/// local wall-clock times (DateTimeKind.Local or Unspecified), the equivalent of Calendar.current.
/// </summary>
public static class LearningCalendar
{
    public const int DayStartHour = 3;

    public static DateTime LearningDate(DateTime local) => local.AddHours(-DayStartHour);
    public static DateTime LearningDate(DateTimeOffset date) => LearningDate(date.LocalDateTime);

    public static string DateKey(DateTimeOffset date) => DateKey(date.LocalDateTime);
    public static string DateKey(DateTime local) => LearningDate(local).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string WeekKey(DateTimeOffset date)
    {
        var d = LearningDate(date);
        return $"{ISOWeek.GetYear(d):D4}-W{ISOWeek.GetWeekOfYear(d):D2}";
    }

    /// The local moment the learning day `key` starts (03:00).
    public static DateTime? Date(string key)
    {
        var parts = key.Split('-');
        if (parts.Length != 3 || !int.TryParse(parts[0], out var y) || !int.TryParse(parts[1], out var m) || !int.TryParse(parts[2], out var d)) return null;
        try { return new DateTime(y, m, d, DayStartHour, 0, 0, DateTimeKind.Local); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    public static DateTime NextDayStart(DateTimeOffset now)
    {
        var start = Date(DateKey(now)) ?? now.LocalDateTime;
        return start.AddDays(1);
    }
}

/// <summary>Port of Models/PodcastCollection.swift.</summary>
public sealed class PodcastCollection
{
    [JsonPropertyName("id")] public Guid Id { get; set; } = Guid.NewGuid();
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("sourcePlaylistID")] public string SourcePlaylistID { get; set; } = "";
    [JsonPropertyName("sourceURL")] public string SourceURL { get; set; } = "";
    [JsonPropertyName("dateAdded")] public DateTimeOffset DateAdded { get; set; } = Clock.Now();
    [JsonPropertyName("sortOrder")] public int SortOrder { get; set; }
    [JsonPropertyName("videoIDs")] public List<string> VideoIDs { get; set; } = [];

    public bool Contains(Podcast podcast) => VideoIDs.Contains(podcast.YoutubeVideoId) || podcast.CollectionIDs.Contains(Id);
}

public sealed record PlaylistEpisode(string VideoID, string Title, string Url, string? ThumbnailURL, int PlaylistIndex);
public sealed record PlaylistPreview(string PlaylistID, string Title, string SourceURL, List<PlaylistEpisode> Episodes, int UnavailableCount);
public sealed record PlaylistImportResult(int Added, int Reused, int Skipped);
