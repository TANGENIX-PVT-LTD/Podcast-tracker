using System.Text.Json;
using System.Text.Json.Nodes;
using PodTrackio.Core;
using PodTrackio.Core.Models;
using Xunit;

namespace PodTrackio.Core.Tests;

/// <summary>
/// Fixtures in Fixtures/ were produced by the macOS Swift encoders (JSONEncoder .iso8601; remote ones with
/// .convertToSnakeCase, through the real DTO source). Each test decodes a fixture and re-encodes it, and
/// the result must be the same JSON (key order aside).
/// </summary>
public class WireFormatTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".json"));

    private static void RoundTrip<T>(string name, JsonSerializerOptions options)
    {
        var source = Fixture(name);
        var value = JsonSerializer.Deserialize<T>(source, options)!;
        var encoded = JsonSerializer.Serialize(value, options);
        AssertSameJson(source, encoded);
    }

    internal static void AssertSameJson(string expected, string actual)
    {
        var a = Normalize(JsonNode.Parse(expected));
        var b = Normalize(JsonNode.Parse(actual));
        Assert.Equal(a, b);
    }

    private static string Normalize(JsonNode? node) => node switch
    {
        null => "null",
        JsonObject o => "{" + string.Join(",", o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"\"{p.Key}\":{Normalize(p.Value)}")) + "}",
        JsonArray a => "[" + string.Join(",", a.Select(Normalize)) + "]",
        JsonValue v when v.TryGetValue<double>(out var d) => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        JsonValue v => v.ToJsonString(),
    };

    [Fact] public void PodcastLocal() => RoundTrip<List<Podcast>>("podcast.local", Json.Local);
    [Fact] public void PodcastRemote() => RoundTrip<List<PodcastDto>>("podcast.remote", Json.Remote);
    [Fact] public void StatsLocal() => RoundTrip<UserStats>("stats.local", Json.Local);
    [Fact] public void StatsRemote() => RoundTrip<UserStatsDto>("stats.remote", Json.Remote);
    [Fact] public void CategoryLocal() => RoundTrip<List<LearningCategory>>("category.local", Json.Local);
    [Fact] public void CategoryRemote() => RoundTrip<List<CategoryDto>>("category.remote", Json.Remote);
    [Fact] public void ActivityLocal() => RoundTrip<List<DailyLearningActivity>>("activity.local", Json.Local);
    [Fact] public void ActivityRemote() => RoundTrip<List<ActivityDto>>("activity.remote", Json.Remote);
    [Fact] public void CollectionLocal() => RoundTrip<List<PodcastCollection>>("collection.local", Json.Local);
    [Fact] public void CollectionRemote() => RoundTrip<List<CollectionDto>>("collection.remote", Json.Remote);
    [Fact] public void SummaryLocal() => RoundTrip<List<PodcastSummary>>("summary.local", Json.Local);
    [Fact] public void SummaryRemote() => RoundTrip<List<SummaryDto>>("summary.remote", Json.Remote);
    [Fact] public void Episode() => RoundTrip<SummaryEpisode>("episode.remote", Json.Remote);
    [Fact] public void QuirkyRequestPayload() => RoundTrip<QuirkyRequest>("quirky.remote", Json.Remote);
    [Fact] public void HabitLoopLocal() => RoundTrip<HabitLoop>("habitloop.local", Json.Local);
    [Fact] public void HabitEventsRemote() => RoundTrip<List<HabitEvent>>("habitevents.remote", Json.Remote);
    [Fact] public void Downloads() => RoundTrip<List<DownloadRecord>>("downloads.local", Json.Local);
    [Fact] public void DownloadSettingsLocal() => RoundTrip<DownloadSettings>("downloadsettings.local", Json.Local);
    [Fact] public void Notifications() => RoundTrip<NotificationPreferences>("notifications.local", Json.Local);
    [Fact] public void Commitments() => RoundTrip<List<FocusCommitment>>("commitment.local", Json.Local);
    [Fact] public void HabitSettingsLocal() => RoundTrip<HabitSettings>("habitsettings.local", Json.Local);
    [Fact] public void Transcript() => RoundTrip<TranscriptDocument>("transcript.local", Json.Local);

    [Fact]
    public void QuirkyConversationsUseSwiftKeyedArray()
    {
        var options = new JsonSerializerOptions(Json.Local);
        options.Converters.Add(new SwiftKeyedArrayConverter<List<QuirkyChatMessage>>());
        RoundTrip<Dictionary<Guid, List<QuirkyChatMessage>>>("quirkychat.local", options);
    }

    [Fact]
    public void ModelToDtoMatchesSwiftEncoding()
    {
        // Converting the decoded local model through the DTO must reproduce the Swift remote fixture.
        var local = JsonSerializer.Deserialize<List<Podcast>>(Fixture("podcast.local"), Json.Local)!;
        AssertSameJson(Fixture("podcast.remote"), JsonSerializer.Serialize(local.Select(p => PodcastDto.From(p, "Science")).ToList(), Json.Remote));
        var summaries = JsonSerializer.Deserialize<List<PodcastSummary>>(Fixture("summary.local"), Json.Local)!;
        AssertSameJson(Fixture("summary.remote"), JsonSerializer.Serialize(summaries.Select(SummaryDto.From).ToList(), Json.Remote));
        var stats = JsonSerializer.Deserialize<UserStats>(Fixture("stats.local"), Json.Local)!;
        AssertSameJson(Fixture("stats.remote"), JsonSerializer.Serialize(UserStatsDto.From(stats), Json.Remote));
        var activity = JsonSerializer.Deserialize<List<DailyLearningActivity>>(Fixture("activity.local"), Json.Local)!;
        AssertSameJson(Fixture("activity.remote"), JsonSerializer.Serialize(activity.Select(ActivityDto.From).ToList(), Json.Remote));
    }

    [Fact]
    public void LegacyCategoryNameMapsToStableId()
    {
        var p = JsonSerializer.Deserialize<Podcast>("""{"title":"t","url":"u","youtubeVideoId":"v","category":"Business"}""", Json.Local)!;
        Assert.Equal("business", p.CategoryID);
        Assert.DoesNotContain("\"category\"", JsonSerializer.Serialize(p, Json.Local));
    }

    [Fact]
    public void PostgrestTimestampsWithOffsetsAndFractionsDecode()
    {
        var dto = JsonSerializer.Deserialize<CategoryDto>(
            """{"id":"x","name":"X","symbol_name":"s","color_token":"red","sort_order":1,"created_at":"2026-09-21T14:13:20.123456+00:00","updated_at":"2026-09-21T19:43:20+05:30"}""", Json.Remote)!;
        Assert.Equal(new DateTimeOffset(2026, 9, 21, 14, 13, 20, TimeSpan.Zero), dto.UpdatedAt);
        Assert.Equal("2026-09-21T14:13:20Z", SwiftDateConverter.Format(dto.CreatedAt));
    }

    [Fact]
    public void SharedSummaryResultDecodes()
    {
        var json = """{"podcast_id":"11111111-2222-3333-4444-555555555555","transcript":null,"summary":{"user_id":"x","podcast_id":"11111111-2222-3333-4444-555555555555","brief":"B","key_topics":[],"major_takeaways":[],"action_plan":[],"dynamic_sections":[],"generated_at":"2026-09-21T14:13:20+00:00","transcript_source":"transcriptAPI","model":"m","action_plan_xp_granted":false}}""";
        var result = JsonSerializer.Deserialize<SharedSummaryResult>(json, Json.Remote)!;
        Assert.Equal("B", result.Summary!.ToModel().Brief);
    }
}
