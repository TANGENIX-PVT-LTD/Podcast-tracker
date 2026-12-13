using System.Text.Json.Serialization;

namespace PodTrackio.Core.Models;

// Supabase row shapes. Keys are what the macOS encoder (convertToSnakeCase) sends, copied per field.

/// <summary>PodcastDTO: every key is always written (PostgREST bulk upserts need identical key sets).</summary>
public sealed class PodcastDto
{
    [JsonPropertyName("id")] public Guid Id { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("youtube_video_id")] public string YoutubeVideoId { get; set; } = "";
    [JsonPropertyName("thumbnail_url"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string? ThumbnailUrl { get; set; }
    [JsonPropertyName("date_added")] public DateTimeOffset DateAdded { get; set; }
    [JsonPropertyName("notes")] public string Notes { get; set; } = "";
    [JsonPropertyName("total_watched_seconds")] public double TotalWatchedSeconds { get; set; }
    [JsonPropertyName("last_watched_date"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] public DateTimeOffset? LastWatchedDate { get; set; }
    [JsonPropertyName("last_playback_position")] public double LastPlaybackPosition { get; set; }
    [JsonPropertyName("is_completed")] public bool IsCompleted { get; set; }
    [JsonPropertyName("completed_at"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] public DateTimeOffset? CompletedAt { get; set; }
    [JsonPropertyName("scheduled_at"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] public DateTimeOffset? ScheduledAt { get; set; }
    [JsonPropertyName("collection_ids"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] public List<Guid>? CollectionIds { get; set; }
    [JsonPropertyName("category_id"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string? CategoryId { get; set; }
    [JsonPropertyName("category"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string? Category { get; set; }
    [JsonPropertyName("duration"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] public double? Duration { get; set; }

    public static PodcastDto From(Podcast m, string legacyCategory) => new()
    {
        Id = m.Id, Title = m.Title, Url = m.Url, YoutubeVideoId = m.YoutubeVideoId, ThumbnailUrl = m.ThumbnailURL,
        DateAdded = m.DateAdded, Notes = m.Notes, TotalWatchedSeconds = m.TotalWatchedSeconds, LastWatchedDate = m.LastWatchedDate,
        LastPlaybackPosition = m.LastPlaybackPosition, IsCompleted = m.IsCompleted, CompletedAt = m.CompletedAt,
        ScheduledAt = m.ScheduledAt, CollectionIds = [.. m.CollectionIDs], CategoryId = m.CategoryID, Category = legacyCategory,
        Duration = m.Duration,
    };

    public Podcast ToModel() => new()
    {
        Id = Id, Title = Title, Url = Url, YoutubeVideoId = YoutubeVideoId, ThumbnailURL = ThumbnailUrl, DateAdded = DateAdded,
        Notes = Notes ?? "", TotalWatchedSeconds = TotalWatchedSeconds, LastWatchedDate = LastWatchedDate,
        LastPlaybackPosition = LastPlaybackPosition, IsCompleted = IsCompleted, CompletedAt = CompletedAt, ScheduledAt = ScheduledAt,
        CollectionIDs = CollectionIds ?? [],
        CategoryID = CategoryId ?? LearningCategory.StableID(Category ?? "General"), Duration = Duration,
    };
}

public sealed class CollectionDto
{
    [JsonPropertyName("id")] public Guid Id { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("source_playlist_id")] public string SourcePlaylistId { get; set; } = "";
    [JsonPropertyName("source_url")] public string SourceUrl { get; set; } = "";
    [JsonPropertyName("date_added")] public DateTimeOffset DateAdded { get; set; }
    [JsonPropertyName("sort_order")] public int SortOrder { get; set; }
    [JsonPropertyName("video_ids")] public List<string> VideoIds { get; set; } = [];

    public static CollectionDto From(PodcastCollection m) => new()
    { Id = m.Id, Title = m.Title, SourcePlaylistId = m.SourcePlaylistID, SourceUrl = m.SourceURL, DateAdded = m.DateAdded, SortOrder = m.SortOrder, VideoIds = [.. m.VideoIDs] };

    public PodcastCollection ToModel() => new()
    { Id = Id, Title = Title, SourcePlaylistID = SourcePlaylistId, SourceURL = SourceUrl, DateAdded = DateAdded, SortOrder = SortOrder, VideoIDs = [.. VideoIds] };
}

public sealed class UserStatsDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("total_seconds_watched")] public double TotalSecondsWatched { get; set; }
    [JsonPropertyName("current_streak")] public int CurrentStreak { get; set; }
    [JsonPropertyName("longest_streak")] public int LongestStreak { get; set; }
    [JsonPropertyName("last_active_date")] public DateTimeOffset? LastActiveDate { get; set; }
    [JsonPropertyName("total_xp")] public int TotalXp { get; set; }
    [JsonPropertyName("weekly_goal_hours")] public double WeeklyGoalHours { get; set; }
    [JsonPropertyName("daily_goal_minutes")] public double DailyGoalMinutes { get; set; }
    [JsonPropertyName("weekly_seconds_watched")] public double WeeklySecondsWatched { get; set; }
    [JsonPropertyName("daily_seconds_watched")] public double DailySecondsWatched { get; set; }
    [JsonPropertyName("week_start_date")] public DateTimeOffset? WeekStartDate { get; set; }
    [JsonPropertyName("day_start_date")] public DateTimeOffset? DayStartDate { get; set; }
    [JsonPropertyName("unlocked_achievement_ids")] public List<string> UnlockedAchievementIds { get; set; } = [];
    [JsonPropertyName("podcasts_completed")] public int PodcastsCompleted { get; set; }
    [JsonPropertyName("total_notes_taken")] public int TotalNotesTaken { get; set; }
    [JsonPropertyName("total_podcasts_added")] public int TotalPodcastsAdded { get; set; }
    [JsonPropertyName("sessions_count")] public int SessionsCount { get; set; }
    [JsonPropertyName("longest_session_seconds")] public double LongestSessionSeconds { get; set; }

    public static UserStatsDto From(UserStats m) => new()
    {
        Id = m.Id, TotalSecondsWatched = m.TotalSecondsWatched, CurrentStreak = m.CurrentStreak, LongestStreak = m.LongestStreak,
        LastActiveDate = m.LastActiveDate, TotalXp = m.TotalXP, WeeklyGoalHours = m.WeeklyGoalHours, DailyGoalMinutes = m.DailyGoalMinutes,
        WeeklySecondsWatched = m.WeeklySecondsWatched, DailySecondsWatched = m.DailySecondsWatched, WeekStartDate = m.WeekStartDate,
        DayStartDate = m.DayStartDate, UnlockedAchievementIds = [.. m.UnlockedAchievementIds], PodcastsCompleted = m.PodcastsCompleted,
        TotalNotesTaken = m.TotalNotesTaken, TotalPodcastsAdded = m.TotalPodcastsAdded, SessionsCount = m.SessionsCount,
        LongestSessionSeconds = m.LongestSessionSeconds,
    };

    public UserStats ToModel() => new()
    {
        Id = Id, TotalSecondsWatched = TotalSecondsWatched, CurrentStreak = CurrentStreak, LongestStreak = LongestStreak,
        LastActiveDate = LastActiveDate, TotalXP = TotalXp, WeeklyGoalHours = WeeklyGoalHours, DailyGoalMinutes = DailyGoalMinutes,
        WeeklySecondsWatched = WeeklySecondsWatched, DailySecondsWatched = DailySecondsWatched, WeekStartDate = WeekStartDate,
        DayStartDate = DayStartDate, UnlockedAchievementIds = UnlockedAchievementIds ?? [], PodcastsCompleted = PodcastsCompleted,
        TotalNotesTaken = TotalNotesTaken, TotalPodcastsAdded = TotalPodcastsAdded, SessionsCount = SessionsCount,
        LongestSessionSeconds = LongestSessionSeconds,
    };
}

public sealed class CategoryDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("symbol_name")] public string SymbolName { get; set; } = "";
    [JsonPropertyName("color_token")] public string ColorToken { get; set; } = "";
    [JsonPropertyName("sort_order")] public int SortOrder { get; set; }
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; set; }
    [JsonPropertyName("updated_at")] public DateTimeOffset UpdatedAt { get; set; }

    public static CategoryDto From(LearningCategory m) => new()
    { Id = m.Id, Name = m.Name, SymbolName = m.SymbolName, ColorToken = m.ColorToken, SortOrder = m.SortOrder, CreatedAt = m.CreatedAt, UpdatedAt = m.UpdatedAt };

    public LearningCategory ToModel() => new()
    { Id = Id, Name = Name.Trim(), SymbolName = SymbolName, ColorToken = ColorToken, SortOrder = SortOrder, CreatedAt = CreatedAt, UpdatedAt = UpdatedAt };
}

public sealed class ActivityDto
{
    [JsonPropertyName("date_key")] public string DateKey { get; set; } = "";
    [JsonPropertyName("watched_seconds")] public double WatchedSeconds { get; set; }
    [JsonPropertyName("sessions")] public int Sessions { get; set; }
    [JsonPropertyName("goal_minutes")] public double GoalMinutes { get; set; }
    [JsonPropertyName("goal_completed")] public bool GoalCompleted { get; set; }
    [JsonPropertyName("xp_earned")] public int XpEarned { get; set; }
    [JsonPropertyName("completed_podcast_ids")] public List<Guid> CompletedPodcastIds { get; set; } = [];
    [JsonPropertyName("xp_awarded_minutes")] public int XpAwardedMinutes { get; set; }
    [JsonPropertyName("daily_goal_xp_awarded")] public bool DailyGoalXpAwarded { get; set; }
    [JsonPropertyName("weekly_goal_xp_awarded")] public bool WeeklyGoalXpAwarded { get; set; }

    public static ActivityDto From(DailyLearningActivity m) => new()
    {
        DateKey = m.DateKey, WatchedSeconds = m.WatchedSeconds, Sessions = m.Sessions, GoalMinutes = m.GoalMinutes, GoalCompleted = m.GoalCompleted,
        XpEarned = m.XpEarned, CompletedPodcastIds = [.. m.CompletedPodcastIDs], XpAwardedMinutes = m.XpAwardedMinutes,
        DailyGoalXpAwarded = m.DailyGoalXPAwarded, WeeklyGoalXpAwarded = m.WeeklyGoalXPAwarded,
    };

    public DailyLearningActivity ToModel() => new()
    {
        DateKey = DateKey, WatchedSeconds = WatchedSeconds, Sessions = Sessions, GoalMinutes = GoalMinutes, GoalCompleted = GoalCompleted,
        XpEarned = XpEarned, CompletedPodcastIDs = [.. CompletedPodcastIds ?? []], XpAwardedMinutes = XpAwardedMinutes,
        DailyGoalXPAwarded = DailyGoalXpAwarded, WeeklyGoalXPAwarded = WeeklyGoalXpAwarded,
    };
}

// Summary rows: nested items are encoded with convertToSnakeCase too, nil optionals omitted.
public sealed class SummaryPointDto
{
    [JsonPropertyName("id")] public Guid Id { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("explanation")] public string Explanation { get; set; } = "";
    [JsonPropertyName("timestamp_seconds")] public double? TimestampSeconds { get; set; }
}

public sealed class SummarySectionDto
{
    [JsonPropertyName("id")] public Guid Id { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("introduction")] public string? Introduction { get; set; }
    [JsonPropertyName("points")] public List<SummaryPointDto> Points { get; set; } = [];
}

public sealed class SummaryTakeawayDto
{
    [JsonPropertyName("id")] public Guid Id { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("explanation")] public string Explanation { get; set; } = "";
}

public sealed class SummaryActionDto
{
    [JsonPropertyName("id")] public Guid Id { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("detail")] public string Detail { get; set; } = "";
    [JsonPropertyName("is_completed")] public bool IsCompleted { get; set; }
}

public sealed class SummaryDto
{
    [JsonPropertyName("podcast_id")] public Guid PodcastId { get; set; }
    [JsonPropertyName("brief")] public string Brief { get; set; } = "";
    [JsonPropertyName("key_topics")] public List<SummaryPointDto> KeyTopics { get; set; } = [];
    [JsonPropertyName("major_takeaways")] public List<SummaryTakeawayDto> MajorTakeaways { get; set; } = [];
    [JsonPropertyName("action_plan")] public List<SummaryActionDto> ActionPlan { get; set; } = [];
    [JsonPropertyName("dynamic_sections")] public List<SummarySectionDto>? DynamicSections { get; set; }
    [JsonPropertyName("generated_at")] public DateTimeOffset GeneratedAt { get; set; }
    [JsonPropertyName("transcript_source")] public string TranscriptSource { get; set; } = "";
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("action_plan_xp_granted")] public bool ActionPlanXpGranted { get; set; }

    public static SummaryDto From(PodcastSummary s) => new()
    {
        PodcastId = s.PodcastID, Brief = s.Brief,
        KeyTopics = s.KeyTopics.Select(t => new SummaryPointDto { Id = t.Id, Title = t.Title, Explanation = t.Explanation, TimestampSeconds = t.TimestampSeconds }).ToList(),
        MajorTakeaways = s.MajorTakeaways.Select(t => new SummaryTakeawayDto { Id = t.Id, Title = t.Title, Explanation = t.Explanation }).ToList(),
        ActionPlan = s.ActionPlan.Select(a => new SummaryActionDto { Id = a.Id, Title = a.Title, Detail = a.Detail, IsCompleted = a.IsCompleted }).ToList(),
        DynamicSections = s.Sections.Select(x => new SummarySectionDto
        {
            Id = x.Id, Title = x.Title, Introduction = x.Introduction,
            Points = x.Points.Select(p => new SummaryPointDto { Id = p.Id, Title = p.Title, Explanation = p.Explanation, TimestampSeconds = p.TimestampSeconds }).ToList(),
        }).ToList(),
        GeneratedAt = s.GeneratedAt, TranscriptSource = s.TranscriptSource, Model = s.Model, ActionPlanXpGranted = s.ActionPlanXPGranted,
    };

    public PodcastSummary ToModel() => new()
    {
        PodcastID = PodcastId, Brief = Brief,
        KeyTopics = (KeyTopics ?? []).Select(t => new PodcastSummary.Topic { Id = t.Id, Title = t.Title, Explanation = t.Explanation, TimestampSeconds = t.TimestampSeconds }).ToList(),
        MajorTakeaways = (MajorTakeaways ?? []).Select(t => new PodcastSummary.Takeaway { Id = t.Id, Title = t.Title, Explanation = t.Explanation }).ToList(),
        ActionPlan = (ActionPlan ?? []).Select(a => new PodcastSummary.ActionStep { Id = a.Id, Title = a.Title, Detail = a.Detail, IsCompleted = a.IsCompleted }).ToList(),
        Sections = (DynamicSections ?? []).Select(x => new PodcastSummary.Section
        {
            Id = x.Id, Title = x.Title, Introduction = x.Introduction,
            Points = x.Points.Select(p => new PodcastSummary.Point { Id = p.Id, Title = p.Title, Explanation = p.Explanation, TimestampSeconds = p.TimestampSeconds }).ToList(),
        }).ToList(),
        GeneratedAt = GeneratedAt, TranscriptSource = TranscriptSource, Model = Model, ActionPlanXPGranted = ActionPlanXpGranted,
    };
}
