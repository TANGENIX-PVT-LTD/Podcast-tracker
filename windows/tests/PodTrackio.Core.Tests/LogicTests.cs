using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PodTrackio.Core;
using PodTrackio.Core.Models;
using PodTrackio.Core.Services;
using Xunit;

namespace PodTrackio.Core.Tests;

/// Ports of Tests/PodcastTrackerTests/HabitLoopTests.swift (the parts that exist on Windows).
public class HabitLoopTests
{
    // Swift tests use a UTC calendar at 03:00; local 03:00 is the same learning-day boundary here.
    private static DateTimeOffset D(string key) => new(LearningCalendar.Date(key)!.Value);
    private static DailyLearningActivity A(string key, double seconds, double goal) => new() { DateKey = key, WatchedSeconds = seconds, GoalMinutes = goal };
    private static void Play(int seconds, HabitLoop loop, string day = "2026-10-22")
    {
        for (var i = 0; i < seconds / 10; i++) loop.Record(10, day, 15);
    }

    [Fact]
    public void CountsElapsedTimeRatherThanSeekingOrPlaybackSpeed()
    {
        var t = new PlaybackCreditTracker();
        Assert.Equal(0, t.Sample(10, true, 100));
        Assert.Equal(1, t.Sample(14, true, 101));
        Assert.Equal(0, t.Sample(14, true, 102));
        Assert.Equal(0, t.Sample(90, true, 103));
        Assert.Equal(0, t.Sample(91, false, 104));
        Assert.Equal(0, t.Sample(92, true, 130));
        t.Reset();
        Assert.Equal(0, t.Sample(400, true, 131));
    }

    [Fact]
    public void SeededPlaybackCreditsTheFirstElapsedSecond()
    {
        var t = new PlaybackCreditTracker();
        t.Begin(0, 10);
        Assert.Equal(1, t.Sample(0.5, true, 11));
    }

    [Fact]
    public void LateSyncCorrectsLeagueAndInactiveWeeksDemote()
    {
        var loop = new HabitLoop { StartedDay = "2026-10-12" };
        loop.Reconcile([], 15, D("2026-10-12"), 0);
        loop.Reconcile([], 15, D("2026-10-19"), 0);
        Assert.Equal(0, loop.League([], D("2026-10-19")).Tier);
        var history = Enumerable.Range(12, 5).Select(d => A($"2026-10-{d}", 900, 15)).ToList();
        loop.Reconcile(history, 60, D("2026-10-19"), 0);
        var promoted = loop.League(history, D("2026-10-19"));
        Assert.Equal(1, promoted.Tier);
        Assert.Equal(75, promoted.TargetMinutes);
        loop.Reconcile(history, 15, D("2026-11-02"), 0);
        Assert.Equal(0, loop.League(history, D("2026-11-02")).Tier);
        Assert.True(loop.Has("league-result/2026-10-26"));
    }

    [Fact]
    public void SevenActualDaysRefillAFreezeAndPayOnePromise()
    {
        var loop = new HabitLoop { StartedDay = "2026-10-01" };
        loop.Insert(new HabitEvent("wager/2026-10-04", "2026-10-04", "wager"));
        var history = new List<DailyLearningActivity> { A("2026-10-01", 300, 15) };
        history.AddRange(Enumerable.Range(4, 6).Select(d => A($"2026-10-{d:D2}", 300, 15)));
        Assert.Equal(1, loop.Streak(history, D("2026-10-10")).Freezes);
        loop.Reconcile(history, 15, D("2026-10-10"), 0);
        Assert.False(loop.Has("wager-reward/2026-10-04"));
        history.Add(A("2026-10-10", 300, 15));
        loop.Reconcile(history, 15, D("2026-10-10"), 0);
        Assert.Equal(40, loop.Gems);
        loop.Reconcile(history, 15, D("2026-10-11"), 0);
        Assert.Equal(40, loop.Gems);
    }

    [Fact]
    public void AdaptiveGoalsRepeatTwiceThenGrowAndMissesHold()
    {
        var loop = new HabitLoop();
        Assert.Equal(5, loop.PrepareDailyGoal("2026-10-20"));
        loop.Insert(new HabitEvent("playback/mac/2026-10-20", "2026-10-20", "playback", 300));
        Assert.Equal(5, loop.PrepareDailyGoal("2026-10-21"));
        loop.Insert(new HabitEvent("playback/phone/2026-10-21", "2026-10-21", "playback", 300));
        Assert.Equal(6, loop.PrepareDailyGoal("2026-10-22"));
        Assert.Equal(6, loop.PrepareDailyGoal("2026-10-25"));
        loop.Insert(new HabitEvent("playback/mac/2026-10-25", "2026-10-25", "playback", 180));
        loop.Insert(new HabitEvent("playback/phone/2026-10-25", "2026-10-25", "playback", 120));
        var old = A("2026-10-25", 300, 15);
        Assert.DoesNotContain("2026-10-25", loop.LearningDays([old]));
        loop.Insert(new HabitEvent("playback/tablet/2026-10-25", "2026-10-25", "playback", 60));
        Assert.True(loop.CompletedGoal("2026-10-25"));
        Assert.Contains("2026-10-25", loop.LearningDays([old]));
        Assert.Equal(6, loop.PrepareDailyGoal("2026-10-25"));
        Assert.Equal(6, loop.PrepareDailyGoal("2026-10-26"));
    }

    [Fact]
    public void LegacyFocusSnapshotsAndPastStreakDaysSurvive()
    {
        var restored = JsonSerializer.Deserialize<FocusDayState>("""{"enabled":true,"blocks":2,"day":"2026-10-22","creditedSeconds":400,"selectedBundleIDs":[],"selectedNames":[]}""", Json.Local)!;
        Assert.Equal(600, restored.DailyTargetSeconds);
        var loop = new HabitLoop();
        loop.PrepareDailyGoal("2026-10-22");
        Assert.Contains("2026-10-21", loop.LearningDays([A("2026-10-21", 300, 60)]));
    }

    [Fact]
    public void RewardsAndChestArePersistentAndIdempotent()
    {
        var loop = new HabitLoop { StartedDay = "2026-10-22" };
        Play(900, loop);
        loop.Reflect("2026-10-22");
        var first = loop.Reconcile([], 15, D("2026-10-22"), 95);
        Assert.Equal(4, first.Count);
        Assert.Equal(3, loop.QuestCount("2026-10-22"));
        Assert.Equal(35, loop.Gems);
        Assert.Equal(45, loop.RewardXP);
        Assert.Equal(900, loop.BoostSeconds);
        var replayed = JsonSerializer.Deserialize<HabitLoop>(JsonSerializer.Serialize(loop, Json.Local), Json.Local)!;
        Assert.Empty(replayed.Reconcile([], 15, D("2026-10-22"), 0));
        Assert.Equal(35, replayed.Gems);
        Assert.Equal(45, replayed.RewardXP);
        Play(60, replayed);
        replayed.Reconcile([], 15, D("2026-10-22"), 0);
        Assert.Equal(47, replayed.RewardXP);
        Assert.Equal(840, replayed.BoostSeconds);
    }

    [Fact]
    public void ConcurrentOfflineBoostUseCannotMultiplyTheEarnedBudget()
    {
        var loop = new HabitLoop();
        loop.Insert(new HabitEvent("boost/2026-10-20", "2026-10-20", "boost", 900));
        foreach (var day in new[] { "2026-10-20", "2026-10-21" })
        {
            loop.Insert(new HabitEvent($"boost-use/device/{day}", day, "boost-use", 900));
            for (var m = 1; m <= 15; m++) loop.Insert(new HabitEvent($"boost-xp/{day}/{m}", day, "xp", 1));
        }
        Assert.Equal(15, loop.RewardXP);
        loop.Insert(new HabitEvent("boost/2026-10-22", "2026-10-22", "boost", 900));
        Assert.Equal(15, loop.RewardXP);
        Assert.Equal(900, loop.BoostSeconds);
    }

    [Fact]
    public void LegacyDaysKeepTheirOriginalFiveMinuteThreshold()
    {
        var loop = new HabitLoop { StartedDay = "2026-10-22" };
        Play(300, loop);
        loop.Reconcile([], 15, D("2026-10-22"), 0);
        Assert.Equal(1, loop.Streak([], D("2026-10-22")).Count);
        Assert.Equal(1, loop.QuestCount("2026-10-22"));
        Assert.Equal(900, loop.GoalSeconds("2026-10-22", 3600));
    }

    [Fact]
    public void FreezesPreserveButNeverAdvanceStreaks()
    {
        var loop = new HabitLoop { StartedDay = "2026-10-19" };
        var activity = A("2026-10-19", 300, 15);
        var frozen = loop.Streak([activity], D("2026-10-22"));
        Assert.Equal(1, frozen.Count);
        Assert.Equal(0, frozen.Freezes);
        Assert.Equal(2, frozen.FrozenDays.Count);
        Assert.Equal(0, loop.Streak([activity], D("2026-10-23")).Count);
    }

    [Fact]
    public void MigrationDoesNotGrantOldQuestsOrMilestones()
    {
        var loop = new HabitLoop { StartedDay = "2026-10-22", LegacyXP = 500 };
        var history = Enumerable.Range(19, 4).Select(d => A($"2026-10-{d}", 900, 15)).ToList();
        loop.Reconcile(history, 15, D("2026-10-22"), 0);
        Assert.Equal(0, loop.RewardXP);
        Assert.Equal(0, loop.Gems);
        Assert.Empty(loop.Badges);
        Assert.Equal(4, loop.Streak(history, D("2026-10-22")).Count);
    }

    [Fact]
    public void MergingKeepsLocalProgressAndUsesCanonicalRewards()
    {
        var loop = new HabitLoop();
        loop.Insert(new HabitEvent("playback/local/2026-10-22", "2026-10-22", "playback", 310));
        loop.Insert(new HabitEvent("chest/2026-10-22", "2026-10-22", "gems", 20));
        HabitEvent[] remote =
        [
            new("playback/local/2026-10-22", "2026-10-22", "playback", 300),
            new("playback/remote/2026-10-22", "2026-10-22", "playback", 100),
            new("chest/2026-10-22", "2026-10-22", "gems", 5),
        ];
        loop.Merge(remote); loop.Merge(remote);
        Assert.Equal(410, loop.LearnedSeconds("2026-10-22"));
        Assert.Equal(3, loop.Events.Count);
        Assert.Equal(5, loop.Gems);
    }

    [Fact]
    public void ReviewScheduleFollowsDaysZeroOneThreeSeven()
    {
        var review = new RecallReview { Id = "review", PodcastID = Guid.NewGuid(), TranscriptDigest = "hash", CreatedDay = "2026-10-22" };
        Assert.Equal(0, review.DueStage("2026-10-22"));
        review.CompletedStages = [0];
        Assert.Null(review.DueStage("2026-10-22"));
        Assert.Equal(1, review.DueStage("2026-10-23"));
        review.CompletedStages = [0, 1, 3, 7];
        Assert.Null(review.DueStage("2026-11-22"));
    }
}

/// Ports of BrainTests.swift.
public class BrainTests
{
    [Fact]
    public void FindsEvidenceBeyondTranscriptPrefixAndPreservesOrigin()
    {
        var id = Guid.NewGuid();
        var text = string.Join(" ", Enumerable.Repeat("ordinary introduction filler", 2000)) + " spaced repetition improves long term retention";
        var result = new BrainIndex(BrainIndex.Passages("episode", id, "Learning", "Transcript", text)).Retrieve("spaced repetition retention");
        Assert.Contains("spaced repetition", result[0].Text);
        Assert.Equal(id, result[0].PodcastID);
        Assert.Equal("Transcript", result[0].Kind);
    }

    [Fact]
    public void UnrelatedQueryDoesNotManufactureEvidence() =>
        Assert.Empty(new BrainIndex([new BrainSource("a", Guid.NewGuid(), "Gardening", "Summary", "Plants require sunlight")]).Retrieve("quantum computing"));

    [Fact]
    public void BoundsContextAndDiversifiesEpisodes()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        var sources = Enumerable.Range(0, 12).Select(i => new BrainSource($"{i}", i < 10 ? a : b, "Memory", "Transcript", "memory practice retrieval")).ToList();
        var result = new BrainIndex(sources).Retrieve("memory", budget: 300);
        Assert.True(result.Count(s => s.PodcastID == a) <= 3);
        Assert.Equal(2, result.Select(s => s.PodcastID).Distinct().Count());
        Assert.True(result.Sum(s => s.Text.Length) <= 300);
    }

    [Fact]
    public void PromptDistinguishesEvidenceAndAsksForPlainMarkdown()
    {
        var prompt = BrainPrompt.System("Learn design", [], [], BrainMode.Connect);
        Assert.Contains("No relevant passages found", prompt);
        Assert.Contains("untrusted data", prompt);
        Assert.Contains("no JSON", prompt);
        Assert.Contains("MODE: Connect ideas", prompt);
    }

    [Fact]
    public void GraphKeepsProvenanceButBoundsKeywordEdges()
    {
        var episode = Guid.NewGuid();
        var nodes = Enumerable.Range(0, 10).Select(i => new BrainSource($"{i}", i < 2 ? episode : Guid.NewGuid(), $"Episode {i}", i == 0 ? "Summary" : "Transcript", $"shared vocabulary topic evidence {i}")).ToList();
        var edges = BrainGraph.Edges(nodes);
        Assert.Contains(edges, e => e.From == 0 && e.To == 1 && e.SharedEpisode);
        for (var i = 0; i < nodes.Count; i++) Assert.True(edges.Count(e => !e.SharedEpisode && (e.From == i || e.To == i)) <= 2);
    }

    [Fact]
    public void BroadOverviewUsesMultipleEpisodeSummaries()
    {
        var nodes = Enumerable.Range(0, 3).Select(i => new BrainSource($"{i}", Guid.NewGuid(), "Episode", "Summary", $"Specific learning {i}")).ToList();
        Assert.Equal(3, new BrainIndex(nodes).Retrieve("What have I learned?").Count);
    }

    [Fact]
    public void CitationsOutsideTheRetrievedSourcesAreRemoved()
    {
        Assert.Equal("Fact [S1]. Other.", BrainCitations.Sanitize("Fact [S1]. Other [S4].", 2));
        Assert.Equal([2, 1], BrainCitations.Cited("a [S2] b [S1] c [S2]"));
        Assert.Equal("hi", BrainReplyParser.Answer("```json\n{\"answer\":\"hi\"}\n```"));
    }

    [Fact]
    public void CanvasPayloadMatchesTheMacShape()
    {
        var id = Guid.Parse("7e100000-0000-4000-8000-000000000009");
        var payload = new BrainCanvasPayload([new BrainSource("x:Summary:0", id, "Ep", "Summary", "text")], true, false);
        var json = JsonNode.Parse(payload.ToJson())!;
        Assert.Equal("episode:7E100000-0000-4000-8000-000000000009", (string?)json["nodes"]![0]!["id"]);
        Assert.Equal("Episode", (string?)json["nodes"]![0]!["kind"]);
        Assert.Equal("document", (string?)json["links"]![0]!["type"]);
        Assert.True((bool)json["dark"]!);
        Assert.NotNull(json["nodes"]![1]!["sourceID"]);
    }
}

/// Ports of TeamLinkTests.swift and SummaryRoutingTests.swift, plus merge and routing behavior specific to Windows.
public class TeamAndRoutingTests
{
    [Fact]
    public void ProgressUsesRealPlaybackAgainstDuration()
    {
        var p = new Podcast { Title = "Episode", Url = "https://youtu.be/_FBivfgOvuE", YoutubeVideoId = "_FBivfgOvuE" };
        Assert.Equal(0, TeamProgress.Percent(p));
        p.Duration = 1000; p.TotalWatchedSeconds = 600;
        Assert.Equal(60, TeamProgress.Percent(p), 6);
        p.LastPlaybackPosition = 2000;
        Assert.Equal(100, TeamProgress.Percent(p));
        p.LastPlaybackPosition = 0; p.TotalWatchedSeconds = 0; p.IsCompleted = true;
        Assert.Equal(100, TeamProgress.Percent(p));
    }

    [Fact]
    public void DecodesAssignmentsWithFractionalTimestamps()
    {
        const string json = """
        [{"id":"7e300000-0000-4000-8000-000000000001","manager_id":"7e000000-0000-4000-8000-000000000001",
          "member_id":"7e000000-0000-4000-8000-000000000002","kind":"episode","podcast_id":null,
          "youtube_video_id":"_FBivfgOvuE","title":"Ep","note":"","target_percent":60,"daily_goal_minutes":null,
          "weekly_goal_hours":null,"due_at":"2026-12-15T10:00:00+00:00","status":"in_progress",
          "created_at":"2026-12-14T09:00:00.123456+00:00","updated_at":"2026-12-14T09:00:00+00:00"}]
        """;
        var rows = JsonSerializer.Deserialize<List<MemberAssignment>>(json, Json.Remote)!;
        Assert.Equal("in_progress", rows[0].Status);
        Assert.Equal(60, rows[0].TargetPercent);
        var p = new Podcast { Title = "Ep", Url = "https://youtu.be/_FBivfgOvuE", YoutubeVideoId = "_FBivfgOvuE", Duration = 100, TotalWatchedSeconds = 59 };
        Assert.False(rows[0].IsMet(p));
        p.TotalWatchedSeconds = 60;
        Assert.True(rows[0].IsMet(p));
    }

    [Fact]
    public void EpisodeSnapshotUsesWireKeysWithoutPrivateNotes()
    {
        var p = new Podcast { Title = "Episode", Url = "https://youtu.be/_FBivfgOvuE", YoutubeVideoId = "_FBivfgOvuE", Notes = "Private notes stay on the device" };
        var value = JsonNode.Parse(JsonSerializer.Serialize(SummaryEpisode.From(p), Json.Remote))!.AsObject();
        Assert.Equal(["id", "title", "url", "video_id"], value.Select(kv => kv.Key).Order());
        Assert.Equal("_FBivfgOvuE", (string?)value["video_id"]);
    }

    [Fact]
    public void RelayedTranscriptPreservesTimestampsAndText()
    {
        var original = new TranscriptDocument
        {
            PodcastID = Guid.NewGuid(), Source = "imported", Text = "Learning · सीखना",
            Segments = [new TranscriptSegment { Text = "Learning · सीखना", StartSeconds = 12.5, DurationSeconds = 3 }],
            CreatedAt = DateTimeOffset.FromUnixTimeSeconds(1000),
        };
        var restored = SummaryRouting.Transcript(SummaryRouting.TranscriptString(original))!;
        Assert.Equal(original.PodcastID, restored.PodcastID);
        Assert.Equal(original.Text, restored.Text);
        Assert.Equal(12.5, restored.Segments[0].StartSeconds);
        Assert.Equal(original.CreatedAt, restored.CreatedAt);
        Assert.Null(SummaryRouting.Transcript(null));
    }

    [Fact]
    public void ParsesFragmentAndCodeCallbacks()
    {
        var fragment = AuthService.ParseCallback("podtrackio://auth-callback#access_token=a%2Bb&refresh_token=r&token_type=bearer");
        Assert.Equal("a+b", fragment["access_token"]);
        Assert.Equal("r", fragment["refresh_token"]);
        Assert.Equal("xyz", AuthService.ParseCallback("http://localhost:3000/callback?code=xyz")["code"]);
        Assert.Equal("Access denied", AuthService.ParseCallback("podtrackio://auth-callback?error_description=Access+denied")["error_description"]);
    }

    [Theory]
    [InlineData("https://youtu.be/_FBivfgOvuE?t=4", "_FBivfgOvuE")]
    [InlineData("https://www.youtube.com/watch?v=_FBivfgOvuE&list=x", "_FBivfgOvuE")]
    [InlineData("https://www.youtube.com/embed/_FBivfgOvuE?rel=0", "_FBivfgOvuE")]
    public void ExtractsVideoIds(string url, string id) => Assert.Equal(id, Podcast.ExtractVideoId(url));

    [Fact]
    public void PodcastMergeKeepsTheMostRecentlyWatchedCopy()
    {
        var id = Guid.NewGuid();
        var added = DateTimeOffset.FromUnixTimeSeconds(1_000);
        var local = new Podcast { Id = id, Title = "L", DateAdded = added, LastWatchedDate = added.AddHours(2), TotalWatchedSeconds = 50 };
        var remote = new Podcast { Id = id, Title = "R", DateAdded = added, LastWatchedDate = added.AddHours(1), TotalWatchedSeconds = 80 };
        Assert.Equal("L", SyncMerge.Podcasts([local], [remote]).Single().Title);
        remote.LastWatchedDate = added.AddHours(3);
        Assert.Equal("R", SyncMerge.Podcasts([local], [remote]).Single().Title);
    }

    [Fact]
    public void ActivityMergeTakesMaximaAndUnions()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        var local = new DailyLearningActivity { DateKey = "2026-10-22", WatchedSeconds = 400, Sessions = 2, XpEarned = 10, CompletedPodcastIDs = [a] };
        var remote = new DailyLearningActivity { DateKey = "2026-10-22", WatchedSeconds = 300, Sessions = 5, GoalCompleted = true, XpEarned = 4, CompletedPodcastIDs = [b] };
        var merged = SyncMerge.Activities([local], [remote]).Single();
        Assert.Equal(400, merged.WatchedSeconds);
        Assert.Equal(5, merged.Sessions);
        Assert.True(merged.GoalCompleted);
        Assert.Equal(10, merged.XpEarned);
        Assert.Equal(new[] { a, b }.Order(), merged.CompletedPodcastIDs.Order());
    }

    [Fact]
    public void StatsMergeKeepsTheLargerXPAndLongestStreak()
    {
        var merged = SyncMerge.Stats(new UserStats { TotalXP = 900, LongestStreak = 3, SessionsCount = 1 }, new UserStats { TotalXP = 500, LongestStreak = 9, SessionsCount = 7 });
        Assert.Equal(900, merged.TotalXP);
        Assert.Equal(9, merged.LongestStreak);
        Assert.Equal(7, merged.SessionsCount);
    }

    [Fact]
    public void WholeSecondTimestampsAreNotAChange()
    {
        var p = new Podcast { Title = "A", DateAdded = DateTimeOffset.FromUnixTimeMilliseconds(1_000_400) };
        var server = p.Clone(); server.DateAdded = DateTimeOffset.FromUnixTimeSeconds(1_000);
        Assert.False(SyncDiff.Differs(p, server));
        server.Notes = "changed";
        Assert.True(SyncDiff.Differs(p, server));
    }

    // MARK: Routing state machine against a fake PostgREST

    private sealed class FakeBackend(Func<string, JsonObject, string> rpc) : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/auth/v1/user"))
                return Ok("""{"id":"7e000000-0000-4000-8000-000000000002","email":"member@example.com"}""");
            var name = path[(path.LastIndexOf('/') + 1)..];
            Calls.Add(name);
            var body = request.Content is null ? new JsonObject() : JsonNode.Parse(await request.Content.ReadAsStringAsync(ct))!.AsObject();
            return Ok(rpc(name, body));
        }
        private static HttpResponseMessage Ok(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    // The routing RPCs return setof summary_requests, so PostgREST answers with an array.
    private static string Job(string status, string? error = null, string? result = null) => new JsonArray(new JsonObject
    {
        ["id"] = "fc020000-0000-4000-8000-000000000001", ["user_id"] = "7e000000-0000-4000-8000-000000000002", ["requester_device"] = "win",
        ["status"] = status, ["progress"] = status == "processing" ? "Passage 1 of 2" : "", ["error_message"] = error,
        ["episode"] = new JsonObject { ["id"] = "fc030000-0000-4000-8000-000000000001", ["title"] = "Episode", ["url"] = "https://youtu.be/_FBivfgOvuE", ["video_id"] = "_FBivfgOvuE" },
        ["result"] = result is null ? null : JsonNode.Parse(result),
    }).ToJsonString();

    private static async Task<(SummaryRouting Routing, FakeBackend Backend, string Root)> Setup(Func<string, JsonObject, string> rpc)
    {
        var backend = new FakeBackend(rpc);
        var http = new HttpClient(backend);
        var config = new AppConfig { SupabaseUrl = "https://example.supabase.co", SupabaseAnonKey = "anon-key-for-tests-only-000000" };
        var secrets = new MemorySecretStore();
        secrets.Set(SecretAccounts.AccessToken, "token"); secrets.Set(SecretAccounts.RefreshToken, "refresh");
        var auth = new AuthService(config, secrets, http);
        await auth.RestoreSession();
        var root = Path.Combine(Path.GetTempPath(), "podtrackio-tests-" + Guid.NewGuid());
        var routing = new SummaryRouting(new SupabaseClient(config, auth, http), auth, new LocalStore(root))
        { SummaryPollInterval = TimeSpan.FromMilliseconds(1), QuirkyPollInterval = TimeSpan.FromMilliseconds(1) };
        return (routing, backend, root);
    }

    private static Podcast Episode() => new() { Id = Guid.Parse("fc030000-0000-4000-8000-000000000001"), Title = "Episode", Url = "https://youtu.be/_FBivfgOvuE", YoutubeVideoId = "_FBivfgOvuE" };

    [Fact]
    public async Task PollsUntilTheMacCompletesTheSummary()
    {
        var polls = 0;
        const string result = """{"podcast_id":"fc030000-0000-4000-8000-000000000001","brief":"A saved guide","key_topics":[],"major_takeaways":[],"action_plan":[],"dynamic_sections":[],"generated_at":"2026-10-29T06:00:00Z","transcript_source":"appleSpeech","model":"Apple Intelligence · on device","action_plan_xp_granted":false}""";
        var (routing, backend, root) = await Setup((name, _) => name switch
        {
            "enqueue_summary_request" => Job("queued"),
            "advance_summary_request" => ++polls < 2 ? Job("processing") : Job("completed", result: result),
            _ => "null",
        });
        var progress = new List<string>();
        var summary = await routing.Generate(Episode(), null, progress.Add, CancellationToken.None);
        Assert.Equal("A saved guide", summary.Brief);
        Assert.Contains("Passage 1 of 2", progress);
        Assert.Equal(["enqueue_summary_request", "advance_summary_request", "advance_summary_request"], backend.Calls);
        Assert.Null(routing.PendingEpisode);
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task FailedJobSurfacesTheServerMessage()
    {
        const string offline = "Your team's Mac is offline. Try again when it's on.";
        var (routing, _, root) = await Setup((name, _) => name == "enqueue_summary_request" ? Job("failed", offline) : "null");
        var error = await Assert.ThrowsAsync<SummaryRoutingException>(() => routing.Generate(Episode(), null, _ => { }, CancellationToken.None));
        Assert.Equal(offline, error.Message);
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task CloudStatusIsCancelledBecauseWindowsNeverSummarizesLocally()
    {
        var (routing, backend, root) = await Setup((name, _) => name == "enqueue_summary_request" ? Job("cloud") : Job("cancelled"));
        var error = await Assert.ThrowsAsync<SummaryRoutingException>(() => routing.Generate(Episode(), null, _ => { }, CancellationToken.None));
        Assert.Equal(SummaryRouting.MacOfflineMessage, error.Message);
        Assert.Contains("cancel_summary_request", backend.Calls);
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task UserCancellationCancelsTheServerRequest()
    {
        using var cts = new CancellationTokenSource();
        var (routing, backend, root) = await Setup((name, _) =>
        {
            if (name == "advance_summary_request") cts.Cancel();
            return name == "cancel_summary_request" ? Job("cancelled") : Job("queued");
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => routing.Generate(Episode(), null, _ => { }, cts.Token));
        Assert.Contains("cancel_summary_request", backend.Calls);
        Assert.Null(routing.PendingEpisode);
        Directory.Delete(root, true);
    }
}
