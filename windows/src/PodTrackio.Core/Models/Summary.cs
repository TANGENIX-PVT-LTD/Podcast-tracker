using System.Text.Json.Serialization;

namespace PodTrackio.Core.Models;

/// <summary>Raw values of TranscriptSource in PodcastSummary.swift.</summary>
public static class TranscriptSource
{
    public const string TranscriptAPI = "transcriptAPI";
    public const string Captions = "captions";
    public const string GroqWhisper = "groqWhisper";
    public const string AppleSpeech = "appleSpeech";
    public const string Imported = "imported";
    public const string Pasted = "pasted";
}

/// <summary>Port of Models/PodcastSummary.swift (local cache form; keys are the Swift CodingKeys).</summary>
public sealed class PodcastSummary
{
    public sealed class Point
    {
        [JsonPropertyName("id")] public Guid Id { get; set; } = Guid.NewGuid();
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        [JsonPropertyName("explanation")] public string Explanation { get; set; } = "";
        [JsonPropertyName("timestampSeconds")] public double? TimestampSeconds { get; set; }
    }

    public sealed class Section
    {
        [JsonPropertyName("id")] public Guid Id { get; set; } = Guid.NewGuid();
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        [JsonPropertyName("introduction")] public string? Introduction { get; set; }
        [JsonPropertyName("points")] public List<Point> Points { get; set; } = [];
    }

    public sealed class Topic
    {
        [JsonPropertyName("id")] public Guid Id { get; set; } = Guid.NewGuid();
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        [JsonPropertyName("explanation")] public string Explanation { get; set; } = "";
        [JsonPropertyName("timestampSeconds")] public double? TimestampSeconds { get; set; }
    }

    public sealed class Takeaway
    {
        [JsonPropertyName("id")] public Guid Id { get; set; } = Guid.NewGuid();
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        [JsonPropertyName("explanation")] public string Explanation { get; set; } = "";
    }

    public sealed class ActionStep
    {
        [JsonPropertyName("id")] public Guid Id { get; set; } = Guid.NewGuid();
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        [JsonPropertyName("detail")] public string Detail { get; set; } = "";
        [JsonPropertyName("isCompleted")] public bool IsCompleted { get; set; }
    }

    [JsonPropertyName("podcastID")] public Guid PodcastID { get; set; }
    [JsonPropertyName("brief")] public string Brief { get; set; } = "";
    [JsonPropertyName("keyTopics")] public List<Topic> KeyTopics { get; set; } = [];
    [JsonPropertyName("majorTakeaways")] public List<Takeaway> MajorTakeaways { get; set; } = [];
    [JsonPropertyName("actionPlan")] public List<ActionStep> ActionPlan { get; set; } = [];
    [JsonPropertyName("sections")] public List<Section> Sections { get; set; } = [];
    [JsonPropertyName("generatedAt")] public DateTimeOffset GeneratedAt { get; set; }
    [JsonPropertyName("transcriptSource")] public string TranscriptSource { get; set; } = Models.TranscriptSource.TranscriptAPI;
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("actionPlanXPGranted")] public bool ActionPlanXPGranted { get; set; }

    [JsonIgnore] public Guid Id => PodcastID;
}

public sealed class TranscriptSegment
{
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("startSeconds")] public double StartSeconds { get; set; }
    [JsonPropertyName("durationSeconds")] public double? DurationSeconds { get; set; }
}

public sealed class TranscriptDocument
{
    [JsonPropertyName("podcastID")] public Guid PodcastID { get; set; }
    [JsonPropertyName("source")] public string Source { get; set; } = TranscriptSource.TranscriptAPI;
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("segments")] public List<TranscriptSegment> Segments { get; set; } = [];
    [JsonPropertyName("createdAt")] public DateTimeOffset CreatedAt { get; set; } = Clock.Now();
}
