using System.Text.Json;
using System.Text.Json.Serialization;

namespace PodTrackio.Core.Models;

/// <summary>SummaryEpisode (SummaryRouting.swift), sent as `p_episode`.</summary>
public sealed class SummaryEpisode
{
    [JsonPropertyName("id")] public Guid Id { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("video_id")] public string VideoID { get; set; } = "";

    public static SummaryEpisode From(Podcast p) => new() { Id = p.Id, Title = p.Title, Url = p.Url, VideoID = p.YoutubeVideoId };
}

/// <summary>A row of public.summary_requests as returned by the routing RPCs.</summary>
public sealed class SummaryJob
{
    [JsonPropertyName("id")] public Guid Id { get; set; }
    [JsonPropertyName("episode")] public SummaryEpisode Episode { get; set; } = new();
    [JsonPropertyName("requester_device")] public string RequesterDevice { get; set; } = "";
    [JsonPropertyName("executor_id")] public string? ExecutorID { get; set; }
    [JsonPropertyName("input_transcript")] public string? InputTranscript { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "queued";
    [JsonPropertyName("progress")] public string Progress { get; set; } = "";
    [JsonPropertyName("error_message")] public string? ErrorMessage { get; set; }
    [JsonPropertyName("result")] public SummaryDto? Result { get; set; }
    [JsonPropertyName("quirky_request")] public QuirkyRequest? QuirkyRequest { get; set; }
    [JsonPropertyName("quirky_reply")] public QuirkyReply? QuirkyReply { get; set; }
}

public static class SummaryJobStatus
{
    public const string Queued = "queued", Processing = "processing", Cloud = "cloud", Completed = "completed", Failed = "failed", Cancelled = "cancelled";
}

/// <summary>A row of public.member_assignments (team link).</summary>
public sealed class MemberAssignment
{
    [JsonPropertyName("id")] public Guid Id { get; set; }
    [JsonPropertyName("manager_id")] public Guid ManagerId { get; set; }
    [JsonPropertyName("member_id")] public Guid MemberId { get; set; }
    [JsonPropertyName("kind")] public string Kind { get; set; } = "episode";
    [JsonPropertyName("podcast_id")] public Guid? PodcastId { get; set; }
    [JsonPropertyName("youtube_video_id")] public string? YoutubeVideoId { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("note")] public string Note { get; set; } = "";
    [JsonPropertyName("target_percent")] public int? TargetPercent { get; set; }
    [JsonPropertyName("daily_goal_minutes")] public double? DailyGoalMinutes { get; set; }
    [JsonPropertyName("weekly_goal_hours")] public double? WeeklyGoalHours { get; set; }
    [JsonPropertyName("due_at")] public DateTimeOffset? DueAt { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "assigned";
    [JsonPropertyName("created_at")] public DateTimeOffset? CreatedAt { get; set; }
    [JsonPropertyName("updated_at")] public DateTimeOffset? UpdatedAt { get; set; }

    /// TeamProgress.isMet: the episode target is reached.
    public bool IsMet(Podcast? podcast) => Kind == "episode" && TargetPercent is { } target && TeamProgress.Percent(podcast) >= target;
}

/// <summary>Port of TeamModels.swift TeamProgress: real playback time against the known duration.</summary>
public static class TeamProgress
{
    public static double Percent(Podcast? podcast)
    {
        if (podcast is null) return 0;
        if (podcast.IsCompleted) return 100;
        if (podcast.Duration is not { } duration || duration <= 0) return 0;
        return Math.Min(100, Math.Max(podcast.TotalWatchedSeconds, podcast.LastPlaybackPosition) / duration * 100);
    }
}

/// <summary>Return value of shared_summary_for_video: {podcast_id, summary (podcast_summaries row), transcript}.</summary>
public sealed class SharedSummaryResult
{
    [JsonPropertyName("podcast_id")] public Guid? PodcastId { get; set; }
    [JsonPropertyName("summary")] public SummaryDto? Summary { get; set; }
    [JsonPropertyName("transcript")] public string? Transcript { get; set; }
}

public sealed class ManagerInfo
{
    [JsonPropertyName("manager_id")] public Guid ManagerId { get; set; }
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = "Your manager";
}

/// <summary>sync_habit_loop response: jsonb_build_object('legacyXP', 'startedDay', 'events').</summary>
public sealed class HabitSyncResponse
{
    [JsonPropertyName("legacyXP")] public int LegacyXP { get; set; }
    [JsonPropertyName("startedDay")] public string StartedDay { get; set; } = "";
    [JsonPropertyName("events")] public List<HabitEvent> Events { get; set; } = [];
}

public static class JsonElementExtensions
{
    public static T? As<T>(this JsonElement element) => element.Deserialize<T>(Json.Remote);
}
