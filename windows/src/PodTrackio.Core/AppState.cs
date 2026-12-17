using System.Diagnostics;
using PodTrackio.Core.Models;
using PodTrackio.Core.Services;

namespace PodTrackio.Core;

/// <summary>
/// Port of ViewModels/AppViewModel.swift without UI types. Call every method on the UI thread; awaits
/// resume on the captured context. `Changed` fires after every observable mutation.
/// </summary>
public sealed class AppState
{
    public LocalStore Store { get; }
    public AuthService Auth { get; }
    public SupabaseClient Cloud { get; }
    public SummaryRouting Routing { get; }
    public MediaStore Media { get; }
    public PlaylistImporter Playlists { get; }
    public ISecretStore Secrets { get; }
    public TranscriptApiClient Transcripts { get; } = new();
    public GroqClient Groq { get; } = new();

    public List<Podcast> Podcasts { get; private set; } = [];
    public UserStats Stats { get; private set; } = new();
    public List<Achievement> Achievements { get; private set; } = Achievement.All();
    public List<LearningCategory> Categories { get; private set; } = LearningCategory.Defaults();
    public List<DailyLearningActivity> Activities { get; private set; } = [];
    public List<PodcastSummary> Summaries { get; private set; } = [];
    public List<PodcastCollection> Collections { get; private set; } = [];
    public List<FocusCommitment> FocusCommitments { get; private set; } = [];
    public Dictionary<Guid, List<QuirkyChatMessage>> QuirkyConversations { get; private set; } = [];
    public HabitSettings HabitSettings { get; private set; } = new();
    public HabitLoop HabitLoop { get; private set; } = new();
    public NotificationPreferences NotificationPreferences { get; private set; } = new();
    public WindowsPreferences Preferences { get; private set; } = new();
    public List<MemberAssignment> Assignments { get; private set; } = [];
    public ManagerInfo? Manager { get; private set; }

    public Podcast? SelectedPodcast { get; private set; }
    public bool IsTracking { get; private set; }
    public double CurrentSessionSeconds { get; private set; }
    public string? HabitMessage { get; set; }
    public string? SyncMessage { get; private set; }
    public DateTimeOffset? LastSyncedAt { get; private set; }
    public FocusCommitment? CompletedCommitment { get; private set; }
    public Achievement? NewlyUnlockedAchievement { get; private set; }
    public int? LevelUp { get; private set; }

    public string SummaryStatus { get; private set; } = "";
    public Guid? SummaryInFlightFor { get; private set; }
    public string? SummaryError { get; private set; }

    public event Action? Changed;
    /// Raised for user-facing moments (achievement, level up, commitment done) so the shell can toast them.
    public event Action<string, string>? Moment;

    private readonly PlaybackCreditTracker _credit = new();
    private readonly WatchProofRecorder _proofRecorder = new();
    private Dictionary<string, WatchProof>? _proofs;
    /// Set by the app: whether the window is behind others or minimized, and whether input has been idle 10 minutes.
    public Func<(bool Background, bool Idle)> WindowSignals { get; set; } = () => (false, false);
    /// Set by the player when the video is muted or at zero volume.
    public bool PlayerMuted { get; set; }
    private Dictionary<string, WatchProof> Proofs => _proofs ??= Store.LoadWatchProofs();
    private WatchProof ProofFor(Podcast p)
    {
        if (!Proofs.TryGetValue(p.YoutubeVideoId, out var proof))
            Proofs[p.YoutubeVideoId] = proof = new WatchProof { YoutubeVideoId = p.YoutubeVideoId, PodcastId = p.Id, UpdatedAt = DateTimeOffset.UtcNow };
        if (p.Duration > 0 && proof.DurationSeconds != p.Duration) proof.SetDuration(p.Duration);
        return proof;
    }
    private readonly Stopwatch _uptime = Stopwatch.StartNew();
    private double _checkpointSeconds;
    private int _previousLevel;
    private bool _syncInFlight;
    private CancellationTokenSource? _summaryCts;
    private readonly Dictionary<Guid, CancellationTokenSource> _progressSync = [];
    private readonly Random _random = new();

    public AppState(LocalStore store, AuthService auth, SupabaseClient cloud, MediaStore media, PlaylistImporter playlists, ISecretStore secrets)
    {
        Store = store; Auth = auth; Cloud = cloud; Media = media; Playlists = playlists; Secrets = secrets;
        Routing = new SummaryRouting(cloud, auth, store);
    }

    private DateTimeOffset Now => Clock.Now();
    private string Today => LearningCalendar.DateKey(Now);
    private double Uptime => _uptime.Elapsed.TotalSeconds;
    private void Notify() => Changed?.Invoke();

    // MARK: Derived values (AppViewModel computed properties)
    public IEnumerable<Podcast> ContinueWatching => Podcasts.Where(p => p.HasProgress).OrderByDescending(p => p.LastWatchedDate ?? p.DateAdded);
    public Podcast? NextPodcast => ContinueWatching.FirstOrDefault() ?? Podcasts.Where(p => !p.IsCompleted).OrderBy(p => p.DateAdded).FirstOrDefault();
    public IEnumerable<Podcast> RecentlyAdded => Podcasts.OrderByDescending(p => p.DateAdded).Take(6);
    public int TodayWatchedMinutes => (int)(HabitLoop.LearnedSeconds(Today) / 60);
    public int TodayRemainingMinutes => Math.Max(0, (int)Math.Ceiling((HabitLoop.GoalSeconds(Today, HabitSettings.CurrentDailyGoalMinutes * 60) - HabitLoop.LearnedSeconds(Today)) / 60));
    public bool StreakProtectedToday => HabitLoop.CompletedGoal(Today);
    public StreakStatus StreakStatus => HabitLoop.Streak(Activities, Now);
    public HabitLeague League => HabitLoop.League(Activities, Now);
    public HashSet<string> CategoriesUsed => Podcasts.Where(p => p.TotalWatchedSeconds > 0).Select(p => p.CategoryID).ToHashSet();
    public FocusCommitment? ActiveCommitment => FocusCommitments.LastOrDefault(c => c.IsActive);
    public LearningCategory? Category(string id) => Categories.FirstOrDefault(c => c.Id == id);
    public PodcastSummary? Summary(Guid podcastId) => Summaries.FirstOrDefault(s => s.PodcastID == podcastId);
    public IEnumerable<Podcast> ScheduledPodcasts => Podcasts.Where(p => p.ScheduledAt is not null && !p.IsCompleted).OrderBy(p => p.ScheduledAt);
    public DailyLearningActivity? Activity(DateTimeOffset date) => Activities.FirstOrDefault(a => a.DateKey == LearningCalendar.DateKey(date));

    // MARK: Load / save
    public void Load()
    {
        Preferences = Store.LoadPreferences();
        Podcasts = Store.LoadPodcasts();
        Stats = Store.LoadStats();
        Achievements = Achievement.Migrate(Store.LoadAchievements());
        Categories = Store.LoadCategories();
        Activities = Store.LoadActivities();
        Summaries = Store.LoadSummaries();
        QuirkyConversations = Store.LoadQuirkyConversations();
        HabitSettings = Store.LoadHabitSettings();
        var owner = OwnerId;
        HabitLoop = Store.LoadHabitLoop(owner) ?? NewLoop(owner);
        HabitMessage = Store.HabitPersistenceError;
        HabitLoop.LastOpenedAt = Now;
        NotificationPreferences = Store.LoadNotificationPreferences();
        FocusCommitments = Store.LoadFocusCommitments();
        Collections = Store.LoadCollections();
        var migration = Now;
        foreach (var p in Podcasts.Where(p => p.IsCompleted && p.CompletedAt is null)) p.CompletedAt = migration;
        Media.Reconcile(Podcasts, migration);
        SeedMissingCategoriesAndRepairReferences();
        PrepareDailyLearningGoal();
        Stats.DailyGoalMinutes = HabitSettings.CurrentDailyGoalMinutes;
        Stats.ResetDailyIfNeeded(Now);
        Stats.ResetWeeklyIfNeeded(Now);
        ReconcileHabitLoop(celebrate: false);
        _previousLevel = Stats.CurrentLevel.Number;
        SaveLocal();
        Notify();
    }

    private string? OwnerId => Auth.UserId?.ToString("D").ToUpperInvariant();

    private HabitLoop NewLoop(string? owner)
    {
        var loop = new HabitLoop { OwnerID = owner, LegacyXP = Stats.TotalXP };
        foreach (var m in new[] { 3, 7, 14, 30, 50, 100, 365 })
            if (Stats.LongestStreak >= m) loop.Insert(new HabitEvent($"milestone/{m}", loop.StartedDay, "baseline", m));
        return loop;
    }

    /// Called when the signed-in account changes: the habit ledger is per owner.
    /// Screenshot preview only (PODTRACKIO_PREVIEW): shows sample team assignments without contacting the server.
    public void UsePreviewTeam(ManagerInfo manager, List<MemberAssignment> assignments)
    {
        Manager = manager; Assignments = assignments; Notify();
    }

    public void AccountChanged()
    {
        Store.SaveHabitLoop(HabitLoop);
        HabitLoop = Store.LoadHabitLoop(OwnerId) ?? NewLoop(OwnerId);
        Assignments = []; Manager = null;
        ReconcileHabitLoop(celebrate: false);
        SaveLocal();
        Notify();
    }

    public void SaveLocal()
    {
        Store.SavePodcasts(Podcasts);
        Store.SaveStats(Stats);
        Store.SaveAchievements(Achievements);
        Store.SaveCategories(Categories);
        Store.SaveActivities(Activities);
        Store.SaveSummaries(Summaries);
        Store.SaveHabitLoop(HabitLoop);
        Store.SaveHabitSettings(HabitSettings);
        Store.SaveNotificationPreferences(NotificationPreferences);
        Store.SaveFocusCommitments(FocusCommitments);
        Store.SaveCollections(Collections);
    }

    public void SavePreferences(Action<WindowsPreferences> change)
    {
        change(Preferences);
        Store.SavePreferences(Preferences);
        Notify();
    }

    public void SaveNotificationPreferences(Action<NotificationPreferences> change)
    {
        change(NotificationPreferences);
        Store.SaveNotificationPreferences(NotificationPreferences);
        Notify();
    }

    /// saveData(): reconcile, save locally, then push every table independently.
    public async void SaveData()
    {
        ReconcileHabitLoop();
        SaveLocal();
        Notify();
        if (!Auth.IsAuthenticated) return;
        var owner = Auth.UserId;
        var (stats, podcasts, categories, activities, summaries, collections, loop) =
            (Stats.Clone(), Podcasts.Select(p => p.Clone()).ToList(), Categories.Select(c => c.Clone()).ToList(), Activities.Select(a => a.Clone()).ToList(),
             Summaries.ToList(), Collections.ToList(), HabitLoop);
        var loopTask = Attempt(() => Cloud.SyncHabitLoop(loop));
        await Task.WhenAll(
            Attempt(() => Cloud.UpsertStats(stats)), Attempt(() => Cloud.UpsertPodcasts(podcasts, categories)),
            Attempt(() => Cloud.UpsertCategories(categories)), Attempt(() => Cloud.UpsertActivities(activities)),
            Attempt(() => Cloud.UpsertSummaries(summaries)), Attempt(() => Cloud.UpsertCollections(collections)));
        if (await loopTask is { } result && Auth.UserId == owner)
        {
            AcceptHabitSync(result);
            SaveLocal();
            Notify();
        }
    }

    private static async Task<T?> Attempt<T>(Func<Task<T>> op) where T : class
    {
        try { return await op(); }
        catch (Exception e) when (e is HttpRequestException or SupabaseException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        { Debug.WriteLine(e.Message); return null; }
    }

    private static async Task<bool> Attempt(Func<Task> op)
    {
        try { await op(); return true; }
        catch (Exception e) when (e is HttpRequestException or SupabaseException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        { Debug.WriteLine(e.Message); return false; }
    }

    private void AcceptHabitSync(HabitSyncResponse result)
    {
        HabitLoop.LegacyXP = result.LegacyXP;
        HabitLoop.StartedDay = result.StartedDay;
        HabitLoop.Merge(result.Events);
        ReconcileHabitLoop(celebrate: false);
    }

    // MARK: Cloud sync (syncWithSupabase)
    public async Task RefreshCloudData()
    {
        PrepareDailyLearningGoal();
        if (!Auth.IsAuthenticated || _syncInFlight) return;
        _syncInFlight = true;
        var owner = Auth.UserId;
        try
        {
            var podcastsTask = Attempt(() => Cloud.FetchPodcasts());
            var statsTask = Attempt(async () => (await Cloud.FetchStats())!);
            var categoriesTask = Attempt(() => Cloud.FetchCategories());
            var activitiesTask = Attempt(() => Cloud.FetchActivities());
            var summariesTask = Attempt(() => Cloud.FetchSummaries());
            var collectionsTask = Attempt(() => Cloud.FetchCollections());
            if (await Attempt(() => Cloud.SyncHabitLoop(HabitLoop)) is { } loop && Auth.UserId == owner)
            {
                AcceptHabitSync(loop);
                SaveLocal();
            }
            var remotePodcasts = await podcastsTask; var remoteStats = await statsTask; var remoteCategories = await categoriesTask;
            var remoteActivities = await activitiesTask; var remoteSummaries = await summariesTask; var remoteCollections = await collectionsTask;
            if (remotePodcasts is null && remoteSummaries is null) { SyncMessage = "Cloud sync unavailable. Your local progress is safe."; return; }
            if (Auth.UserId != owner) return;
            if (remotePodcasts is not null) Podcasts = SyncMerge.Podcasts(Podcasts, remotePodcasts);
            if (remoteStats is not null) Stats = SyncMerge.Stats(Stats, remoteStats);
            if (remoteCategories is { Count: > 0 }) Categories = SyncMerge.Categories(Categories, remoteCategories);
            if (remoteActivities is { Count: > 0 }) Activities = SyncMerge.Activities(Activities, remoteActivities);
            if (remoteSummaries is { Count: > 0 }) Summaries = SyncMerge.Summaries(Summaries, remoteSummaries);
            if (remoteCollections is { Count: > 0 }) Collections = SyncMerge.Collections(Collections, remoteCollections);
            ReconcileHabitLoop(celebrate: false);
            SeedMissingCategoriesAndRepairReferences();
            RestoreAchievementUnlocks();
            SaveLocal();
            RefreshSelected();
            Notify();

            // Upload only what the server is missing or has older.
            var serverPodcasts = (remotePodcasts ?? []).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
            var changedPodcasts = remotePodcasts is null ? [] : Podcasts.Where(p => SyncDiff.Differs(p, serverPodcasts.GetValueOrDefault(p.Id))).Select(p => p.Clone()).ToList();
            var serverSummaries = (remoteSummaries ?? []).GroupBy(s => s.PodcastID).ToDictionary(g => g.Key, g => g.First());
            var changedSummaries = remoteSummaries is null ? [] : Summaries.Where(s => SyncDiff.Differs(s, serverSummaries.GetValueOrDefault(s.PodcastID))).ToList();
            var serverCollections = (remoteCollections ?? []).GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
            var changedCollections = remoteCollections is null ? [] : Collections.Where(c => SyncDiff.Differs(c, serverCollections.GetValueOrDefault(c.Id))).ToList();
            var categories = Categories.Select(c => c.Clone()).ToList();
            await Task.WhenAll(
                changedPodcasts.Count == 0 ? Task.FromResult(true) : Attempt(() => Cloud.UpsertPodcasts(changedPodcasts, categories)),
                changedSummaries.Count == 0 ? Task.FromResult(true) : Attempt(() => Cloud.UpsertSummaries(changedSummaries)),
                changedCollections.Count == 0 ? Task.FromResult(true) : Attempt(() => Cloud.UpsertCollections(changedCollections)),
                Attempt(() => Cloud.UpsertStats(Stats.Clone())));
            LastSyncedAt = Now;
            SyncMessage = null;
            await RefreshTeam();
        }
        finally
        {
            _syncInFlight = false;
            Notify();
        }
    }

    // MARK: Team link (member side)
    public async Task RefreshTeam()
    {
        if (!Auth.IsAuthenticated) return;
        var owner = Auth.UserId;
        var manager = await Attempt(async () => (await Cloud.MyManager())!);
        var assignments = await Attempt(() => Cloud.FetchMyAssignments());
        if (Auth.UserId != owner) return;
        Manager = manager;
        if (assignments is not null) Assignments = assignments.Where(a => a.Status != "cancelled").ToList();
        if (manager is not null) await ApplyAssignments();
        Notify();
    }

    public Podcast? PodcastFor(MemberAssignment a) =>
        Podcasts.FirstOrDefault(p => a.PodcastId is { } id && p.Id == id) ?? Podcasts.FirstOrDefault(p => p.YoutubeVideoId == a.YoutubeVideoId);

    public async Task SetAssignmentStatus(MemberAssignment a, string status)
    {
        if (await Attempt(() => Cloud.UpdateAssignmentStatus(a.Id, status))) a.Status = status;
        Notify();
    }

    private Guid? AppliedGoalId
    {
        get => Preferences.AppliedTeamGoal;
        set { Preferences.AppliedTeamGoal = value; Store.SavePreferences(Preferences); }
    }

    /// TeamStore.applyAssignments: adopt the newest goal and report episode targets as they are met.
    private async Task ApplyAssignments()
    {
        if (Assignments.FirstOrDefault(a => a.Kind == "goal" && a.Status != "cancelled") is { } goal && goal.Id != AppliedGoalId)
        {
            if (goal.DailyGoalMinutes is { } minutes) { Stats.DailyGoalMinutes = minutes; SetDailyGoal(minutes); }
            if (goal.WeeklyGoalHours is { } hours) SetWeeklyGoal(hours);
            AppliedGoalId = goal.Id;
            await Attempt(() => Cloud.UpdateAssignmentStatus(goal.Id, "in_progress"));
        }
        await AdvanceAssignments();
    }

    private async Task AdvanceAssignments()
    {
        foreach (var a in Assignments.Where(a => a.Kind == "episode" && a.Status is not ("completed" or "cancelled")).ToList())
        {
            var podcast = Podcasts.FirstOrDefault(p => p.YoutubeVideoId == a.YoutubeVideoId);
            if (a.IsMet(podcast)) await SetAssignmentStatus(a, "completed");
            else if (a.Status == "assigned" && TeamProgress.Percent(podcast) > 0) await SetAssignmentStatus(a, "in_progress");
        }
    }

    public void SetDailyGoal(double minutes)
    {
        if (!double.IsFinite(minutes) || minutes is < 5 or > 240) return;
        // Today's dated target stays fixed; preference edits apply on the next learning day.
        PrepareDailyLearningGoal();
        SaveData();
    }

    /// After adding an episode: upload it, then ask for the manager's existing summary (TeamStore.pullSharedSummary).
    private async Task PullSharedSummary(Podcast podcast)
    {
        if (!Auth.IsAuthenticated) return;
        try
        {
            await Cloud.UpsertPodcasts([podcast.Clone()], Categories.Select(c => c.Clone()).ToList());
            var shared = await Cloud.SharedSummaryForVideo(podcast.YoutubeVideoId);
            if (shared?.Summary is { } dto)
            {
                var summary = dto.ToModel();
                summary.PodcastID = podcast.Id;
                StoreSummary(summary);
            }
            if (SummaryRouting.Transcript(shared?.Transcript) is { } doc) { doc.PodcastID = podcast.Id; Store.SaveTranscript(doc); }
        }
        catch (Exception e) when (e is HttpRequestException or SupabaseException or TaskCanceledException or System.Text.Json.JsonException)
        { Debug.WriteLine("Shared summary unavailable: " + e.Message); }
    }

    // MARK: Habit loop
    public void ReconcileHabitLoop(bool celebrate = true)
    {
        PrepareDailyLearningGoal();
        var wins = HabitLoop.Reconcile(Activities, HabitSettings.CurrentDailyGoalMinutes, Now, _random.Next(100));
        Stats.TotalXP = HabitLoop.LegacyXP + HabitLoop.RewardXP;
        RecomputeStreak();
        if (celebrate) PresentLevelUpIfNeeded(); else _previousLevel = Stats.CurrentLevel.Number;
        if (celebrate && wins.Count > 0) { HabitMessage = wins[^1]; Moment?.Invoke("PodTrackio", wins[^1]); }
        var today = Today;
        if (StreakProtectedToday && HabitLoop.Insert(new HabitEvent($"celebrated/{HabitLoop.DeviceID}/{today}", today, "baseline")) && celebrate)
            Moment?.Invoke("Streak protected", "Today's goal is done. Nice work.");
    }

    private void PrepareDailyLearningGoal()
    {
        HabitSettings.CurrentDailyGoalMinutes = HabitLoop.PrepareDailyGoal(Today);
        Stats.DailyGoalMinutes = HabitSettings.CurrentDailyGoalMinutes;
    }

    public async Task PurchaseHabitItem(string item)
    {
        if (!Auth.IsAuthenticated) { HabitMessage = "Sign in and sync to spend shared gems. Learning and earning work offline."; Notify(); return; }
        var owner = Auth.UserId;
        try
        {
            var result = await Cloud.SyncHabitLoop(HabitLoop, item, Guid.NewGuid().ToString("D").ToUpperInvariant());
            if (Auth.UserId != owner) return;
            AcceptHabitSync(result);
            SaveLocal();
            HabitMessage = item == "freeze" ? "Freeze refilled." : "Seven-day promise started · 20 gems staked · 40 back for seven learning days.";
        }
        catch (Exception e) when (e is HttpRequestException or SupabaseException or InvalidOperationException) { HabitMessage = "Purchase unavailable: " + e.Message; }
        Notify();
    }

    public void FinishRecall(string reviewId, int stage, int correct)
    {
        var review = HabitLoop.Reviews.FirstOrDefault(r => r.Id == reviewId);
        if (review is null || correct is < 0 or > 3 || review.DueStage(Today) != stage) return;
        review.CompletedStages.Add(stage);
        HabitLoop.Reflect(Today);
        HabitLoop.Insert(new HabitEvent($"recall/{review.PodcastID.ToString("D").ToUpperInvariant()}/{review.CreatedDay}/{stage}", Today, "xp", 10));
        HabitMessage = $"Review complete · {correct}/3 correct · +10 XP. Next reviews: days 1, 3 and 7.";
        SaveData();
    }

    // MARK: Library
    public bool AddPodcast(string title, string url, string categoryId)
    {
        if (Podcast.ExtractVideoId(url.Trim()) is not { } videoId || Category(categoryId) is null) return false;
        if (Podcasts.Any(p => p.YoutubeVideoId == videoId)) return false;
        var podcast = new Podcast
        {
            Title = string.IsNullOrWhiteSpace(title) ? "YouTube episode" : title.Trim(), Url = url.Trim(), YoutubeVideoId = videoId,
            ThumbnailURL = $"https://img.youtube.com/vi/{videoId}/mqdefault.jpg", CategoryID = categoryId, DateAdded = Clock.Truncate(Now),
        };
        Podcasts.Add(podcast);
        Stats.TotalPodcastsAdded++;
        CheckAchievements();
        SaveData();
        _ = PullSharedSummary(podcast);
        return true;
    }

    public PlaylistImportResult ImportPlaylist(PlaylistPreview preview, string categoryId)
    {
        if (Category(categoryId) is null) return new(0, 0, preview.Episodes.Count + preview.UnavailableCount);
        var ordered = preview.Episodes.OrderBy(e => e.PlaylistIndex).ToList();
        var latest = ordered.Select(e => e.VideoID).ToList();
        var collection = Collections.FirstOrDefault(c => c.SourcePlaylistID == preview.PlaylistID);
        if (collection is not null)
        {
            collection.Title = preview.Title; collection.SourceURL = preview.SourceURL;
            collection.VideoIDs = latest.Concat(collection.VideoIDs.Where(v => !latest.Contains(v))).ToList();
        }
        else
        {
            collection = new PodcastCollection { Title = preview.Title, SourcePlaylistID = preview.PlaylistID, SourceURL = preview.SourceURL, SortOrder = Collections.Count, VideoIDs = latest, DateAdded = Clock.Truncate(Now) };
            Collections.Add(collection);
        }
        int added = 0, reused = 0;
        foreach (var e in ordered)
        {
            if (Podcasts.FirstOrDefault(p => p.YoutubeVideoId == e.VideoID) is { } existing)
            {
                if (!existing.CollectionIDs.Contains(collection.Id)) existing.CollectionIDs.Add(collection.Id);
                reused++;
            }
            else
            {
                Podcasts.Add(new Podcast { Title = e.Title, Url = e.Url, YoutubeVideoId = e.VideoID, ThumbnailURL = e.ThumbnailURL, CollectionIDs = [collection.Id], CategoryID = categoryId, DateAdded = Clock.Truncate(Now) });
                added++;
            }
        }
        Stats.TotalPodcastsAdded += added;
        CheckAchievements();
        SaveData();
        return new(added, reused, preview.UnavailableCount);
    }

    public void DeleteCollection(PodcastCollection collection)
    {
        Collections.RemoveAll(c => c.Id == collection.Id);
        foreach (var p in Podcasts) p.CollectionIDs.Remove(collection.Id);
        SaveData();
        _ = Attempt(() => Cloud.DeleteCollection(collection.Id));
    }

    public void RemovePodcast(Podcast podcast)
    {
        Podcasts.RemoveAll(p => p.Id == podcast.Id);
        Summaries.RemoveAll(s => s.PodcastID == podcast.Id);
        if (SelectedPodcast?.Id == podcast.Id) { StopTracking(); SelectedPodcast = null; }
        if (Podcasts.All(p => p.YoutubeVideoId != podcast.YoutubeVideoId)) Media.Delete(podcast.YoutubeVideoId);
        SaveData();
        _ = Attempt(() => Cloud.DeletePodcast(podcast.Id));
    }

    public void Select(Podcast? podcast)
    {
        if (IsTracking && SelectedPodcast?.Id != podcast?.Id) StopTracking();
        SelectedPodcast = podcast is null ? null : Podcasts.FirstOrDefault(p => p.Id == podcast.Id) ?? podcast;
        Notify();
    }

    public void UpdateNotes(Guid podcastId, string notes)
    {
        if (!string.IsNullOrWhiteSpace(notes)) HabitLoop.Reflect(Today);
        if (Podcasts.FirstOrDefault(p => p.Id == podcastId) is not { } p) return;
        var firstNote = string.IsNullOrWhiteSpace(p.Notes) && !string.IsNullOrWhiteSpace(notes);
        p.Notes = notes;
        if (firstNote) { Stats.TotalNotesTaken++; AwardXP(10, Now); }
        CheckAchievements();
        SaveData();
    }

    public void MarkCompleted(Podcast podcast, bool manual = true)
    {
        if (Podcasts.FirstOrDefault(p => p.Id == podcast.Id) is not { IsCompleted: false } p) return;
        var completedAt = Clock.Truncate(Now);
        if (manual && MediaStore.IsValidVideoId(p.YoutubeVideoId))
        {
            var proof = ProofFor(p);
            proof.ManualCompletedAt = completedAt;
            proof.ManualCompletedPercent = Math.Round(proof.WatchedPercent, 1);
            proof.UpdatedAt = DateTimeOffset.UtcNow;
            Store.SaveWatchProofs(Proofs);
            ScheduleProgressSync(p);
        }
        p.IsCompleted = true; p.CompletedAt = completedAt; p.ScheduledAt = null;
        Media.MarkCompleted(p.YoutubeVideoId, completedAt);
        Stats.PodcastsCompleted++;
        AwardXP(20, Now);
        MutateTodayActivity(a => a.CompletedPodcastIDs.Add(p.Id));
        CheckAchievements();
        SaveData();
    }

    public void Schedule(Podcast podcast, DateTimeOffset? date)
    {
        if (Podcasts.FirstOrDefault(p => p.Id == podcast.Id) is not { } p) return;
        p.ScheduledAt = date is { } d ? Clock.Truncate(d) : null;
        SaveData();
    }

    public void SetCategory(Podcast podcast, string categoryId)
    {
        if (Podcasts.FirstOrDefault(p => p.Id == podcast.Id) is not { } p || Category(categoryId) is null) return;
        p.CategoryID = categoryId;
        SaveData();
    }

    // MARK: Categories
    public void CreateCategory(string name, string symbol, string color)
    {
        var value = CategoryOperations.ValidatedName(name, null, Categories);
        Categories.Add(new LearningCategory(Guid.NewGuid().ToString().ToLowerInvariant(), value, symbol, color, Categories.Count) { CreatedAt = Clock.Truncate(Now), UpdatedAt = Clock.Truncate(Now) });
        SaveData();
    }

    public void UpdateCategory(string id, string name, string color)
    {
        var c = Categories.FirstOrDefault(c => c.Id == id) ?? throw CategoryValidationException.NotFound;
        c.Name = CategoryOperations.ValidatedName(name, id, Categories);
        c.ColorToken = color;
        c.UpdatedAt = Clock.Truncate(Now);
        SaveData();
    }

    public void MoveCategory(string id, int offset)
    {
        var index = Categories.FindIndex(c => c.Id == id);
        var target = index + offset;
        if (index < 0 || target < 0 || target >= Categories.Count) return;
        (Categories[index], Categories[target]) = (Categories[target], Categories[index]);
        for (var i = 0; i < Categories.Count; i++) { Categories[i].SortOrder = i; Categories[i].UpdatedAt = Clock.Truncate(Now); }
        SaveData();
    }

    public void DeleteCategory(string id, string? replacementId)
    {
        CategoryOperations.Delete(id, replacementId, Categories, Podcasts);
        SaveData();
        _ = Attempt(() => Cloud.ReassignAndDeleteCategory(id, replacementId));
    }

    private void SeedMissingCategoriesAndRepairReferences()
    {
        if (Categories.Count == 0) Categories = LearningCategory.Defaults();
        if (Categories.All(c => c.Id != LearningCategory.GeneralID)) Categories.Add(LearningCategory.Defaults()[0]);
        var valid = Categories.Select(c => c.Id).ToHashSet();
        foreach (var p in Podcasts.Where(p => !valid.Contains(p.CategoryID))) p.CategoryID = LearningCategory.GeneralID;
    }

    // MARK: Focus rescue / commitments
    public void PrepareCommitment(Podcast podcast, int minutes, string cue)
    {
        if (minutes <= 0) return;
        if (IsTracking && SelectedPodcast?.Id != podcast.Id) StopTracking();
        foreach (var c in FocusCommitments.Where(c => c.IsActive)) c.Cancel(Now);
        FocusCommitments.Add(new FocusCommitment { PodcastID = podcast.Id, Cue = cue, TargetSeconds = minutes * 60, CreatedAt = Clock.Truncate(Now) });
        CompletedCommitment = null;
        Select(podcast);
        SaveLocal();
        Notify();
    }

    public void CancelActiveCommitment()
    {
        ActiveCommitment?.Cancel(Now);
        SaveLocal();
        Notify();
    }

    public void ExtendCommitment(int minutes) { if (SelectedPodcast is { } p) PrepareCommitment(p, minutes, "momentum"); }
    public void DismissCompletedCommitment() { CompletedCommitment = null; Notify(); }

    // MARK: Playback tracking
    public void HandlePlaybackState(Podcast podcast, bool isPlaying)
    {
        if (isPlaying)
        {
            if (IsTracking && SelectedPodcast?.Id != podcast.Id) StopTracking();
            if (!IsTracking) StartTracking(podcast);
        }
        else if (IsTracking && SelectedPodcast?.Id == podcast.Id) StopTracking();
    }

    private void StartTracking(Podcast podcast)
    {
        if (IsTracking) return;
        SelectedPodcast = Podcasts.FirstOrDefault(p => p.Id == podcast.Id) ?? podcast;
        IsTracking = true;
        CurrentSessionSeconds = 0;
        Stats.SessionsCount++;
        Stats.ResetDailyIfNeeded(Now);
        Stats.ResetWeeklyIfNeeded(Now);
        MutateTodayActivity(a => a.Sessions++);
        _credit.Begin(SelectedPodcast.LastPlaybackPosition, Uptime);
        _proofRecorder.Begin(SelectedPodcast.LastPlaybackPosition, Uptime);
        Notify();
    }

    public void StopTracking()
    {
        if (!IsTracking) return;
        IsTracking = false;
        _credit.Reset();
        _proofRecorder.Reset();
        if (_proofs is not null) Store.SaveWatchProofs(_proofs);
        ReconcileHabitLoop();
        Stats.LongestSessionSeconds = Math.Max(Stats.LongestSessionSeconds, CurrentSessionSeconds);
        CurrentSessionSeconds = 0;
        RecomputeStreak();
        CheckAchievements();
        SaveData();
    }

    private void TickTracking(double seconds)
    {
        Stats.ResetDailyIfNeeded(Now);
        Stats.ResetWeeklyIfNeeded(Now);
        CurrentSessionSeconds += seconds;
        Stats.TotalSecondsWatched += seconds;
        Stats.DailySecondsWatched += seconds;
        Stats.WeeklySecondsWatched += seconds;
        var now = Now;
        var key = LearningCalendar.DateKey(now);
        PrepareDailyLearningGoal();
        var wasProtected = StreakProtectedToday;
        var blocksBefore = (int)(HabitLoop.LocalSeconds(key) / 300);
        HabitLoop.Record(seconds, key, HabitSettings.CurrentDailyGoalMinutes);
        if (Podcasts.FirstOrDefault(p => p.Id == SelectedPodcast?.Id) is { } p)
        {
            p.TotalWatchedSeconds += seconds;
            p.LastWatchedDate = Clock.Truncate(now);
            SelectedPodcast = p;
        }
        if (SelectedPodcast is { } selected && FocusCommitments.LastOrDefault(c => c.PodcastID == selected.Id && c.IsActive) is { } commitment
            && commitment.RecordWatched(seconds, now))
        {
            CompletedCommitment = commitment;
            Moment?.Invoke("Promise kept", $"You finished {commitment.TargetSeconds / 60:0} focused minutes.");
        }
        MutateTodayActivity(a =>
        {
            a.WatchedSeconds += seconds;
            a.GoalMinutes = HabitSettings.CurrentDailyGoalMinutes;
            ProgressionEngine.AwardNewTrackedMinutes(a);
            if (!a.GoalCompleted && a.WatchedSeconds >= a.GoalMinutes * 60)
            {
                a.GoalCompleted = true;
                if (!a.DailyGoalXPAwarded) { a.DailyGoalXPAwarded = true; HabitLoop.Insert(new HabitEvent($"daily-goal/{key}", key, "xp", 25)); }
            }
        });
        _checkpointSeconds += seconds;
        if (_checkpointSeconds >= 15 || (!wasProtected && StreakProtectedToday) || (int)(HabitLoop.LocalSeconds(key) / 300) > blocksBefore)
        {
            _checkpointSeconds = 0;
            ReconcileHabitLoop();
            SaveLocal();
            if (!wasProtected && StreakProtectedToday) SaveData();
        }
        AwardWeeklyGoalIfNeeded();
    }

    /// Reported by the player about once per second.
    public void UpdatePlaybackPosition(Guid podcastId, double position)
    {
        if (!double.IsFinite(position) || position < 0 || Podcasts.FirstOrDefault(p => p.Id == podcastId) is not { } p) return;
        var playing = IsTracking && SelectedPodcast?.Id == podcastId;
        if (MediaStore.IsValidVideoId(p.YoutubeVideoId))
        {
            var signals = WindowSignals();
            _proofRecorder.Sample(ProofFor(p), position, playing, Uptime, new WatchContext(signals.Background, PlayerMuted, signals.Idle));
        }
        var seconds = _credit.Sample(position, playing, Uptime);
        if (seconds > 0) TickTracking(seconds);
        p.LastPlaybackPosition = position;
        if (seconds > 0) p.LastWatchedDate = Clock.Truncate(Now);
        Store.SavePodcasts(Podcasts);
        ScheduleProgressSync(p);
        RefreshSelected();
        Notify();
    }

    public void UpdateDuration(Guid podcastId, double duration)
    {
        if (!double.IsFinite(duration) || duration <= 0 || Podcasts.FirstOrDefault(p => p.Id == podcastId) is not { } p) return;
        if (p.Duration == duration) return;
        p.Duration = duration;
        RefreshSelected();
    }

    private void ScheduleProgressSync(Podcast podcast)
    {
        if (_progressSync.Remove(podcast.Id, out var old)) old.Cancel();
        var cts = new CancellationTokenSource();
        _progressSync[podcast.Id] = cts;
        var snapshot = podcast.Clone();
        var categories = Categories.Select(c => c.Clone()).ToList();
        var proof = _proofs is not null && _proofs.TryGetValue(podcast.YoutubeVideoId, out var found) ? found.Clone() : null;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(4), cts.Token);
                if (Auth.IsAuthenticated) await Cloud.UpsertPodcasts([snapshot], categories, cts.Token);
                if (Auth.IsAuthenticated && proof is not null)
                {
                    try { await Cloud.UpsertWatchProofs([proof], cts.Token); }
                    catch (SupabaseException) { }
                }
            }
            catch (Exception e) when (e is OperationCanceledException or HttpRequestException or SupabaseException) { }
        });
    }

    private void RefreshSelected()
    {
        if (SelectedPodcast is { } s) SelectedPodcast = Podcasts.FirstOrDefault(p => p.Id == s.Id) ?? s;
    }

    public void SetWeeklyGoal(double hours) { Stats.WeeklyGoalHours = hours; SaveData(); }

    private void MutateTodayActivity(Action<DailyLearningActivity> mutation)
    {
        var key = Today;
        var activity = Activities.FirstOrDefault(a => a.DateKey == key);
        if (activity is null) { activity = new DailyLearningActivity { DateKey = key, GoalMinutes = HabitSettings.CurrentDailyGoalMinutes }; Activities.Add(activity); }
        mutation(activity);
    }

    private void AwardXP(int amount, DateTimeOffset date)
    {
        var key = LearningCalendar.DateKey(date);
        var id = amount == 100 ? $"weekly-goal/{LearningCalendar.WeekKey(date)}" : $"activity/{Guid.NewGuid().ToString("D").ToUpperInvariant()}";
        HabitLoop.Insert(new HabitEvent(id, key, "xp", amount));
        Stats.TotalXP = HabitLoop.LegacyXP + HabitLoop.RewardXP;
        var activity = Activities.FirstOrDefault(a => a.DateKey == key);
        if (activity is not null) activity.XpEarned += amount;
        else Activities.Add(new DailyLearningActivity { DateKey = key, GoalMinutes = HabitSettings.CurrentDailyGoalMinutes, XpEarned = amount });
        PresentLevelUpIfNeeded();
    }

    private void AwardWeeklyGoalIfNeeded()
    {
        if (Stats.WeeklyGoalProgress < 1) return;
        var week = LearningCalendar.WeekKey(Now);
        if (HabitSettings.LastWeeklyGoalAwardKey == week) return;
        HabitSettings.LastWeeklyGoalAwardKey = week;
        MutateTodayActivity(a => a.WeeklyGoalXPAwarded = true);
        AwardXP(100, Now);
    }

    private void PresentLevelUpIfNeeded()
    {
        var level = Stats.CurrentLevel.Number;
        if (level > _previousLevel)
        {
            _previousLevel = level; LevelUp = level;
            Moment?.Invoke("Level up", $"You reached level {level}: {Stats.CurrentLevel.Title}.");
        }
    }

    private void RecomputeStreak()
    {
        var status = HabitLoop.Streak(Activities, Now);
        Stats.CurrentStreak = status.Count;
        Stats.LongestStreak = Math.Max(Stats.LongestStreak, status.Count);
        if (StreakProtectedToday) Stats.LastActiveDate = Clock.Truncate(Now);
    }

    public void CheckAchievements()
    {
        var used = CategoriesUsed.Count;
        var checks = new Dictionary<string, bool>
        {
            ["first_listen"] = Stats.TotalSecondsWatched > 0, ["one_hour"] = Stats.TotalHoursWatched >= 1,
            ["five_hours"] = Stats.TotalHoursWatched >= 5, ["ten_hours"] = Stats.TotalHoursWatched >= 10,
            ["twentyfive_hours"] = Stats.TotalHoursWatched >= 25, ["fifty_hours"] = Stats.TotalHoursWatched >= 50,
            ["hundred_hours"] = Stats.TotalHoursWatched >= 100, ["streak_3"] = Stats.LongestStreak >= 3,
            ["streak_7"] = Stats.LongestStreak >= 7, ["streak_14"] = Stats.LongestStreak >= 14,
            ["streak_30"] = Stats.LongestStreak >= 30, ["streak_100"] = Stats.LongestStreak >= 100,
            ["first_note"] = Stats.TotalNotesTaken >= 1, ["ten_notes"] = Stats.TotalNotesTaken >= 10,
            ["twentyfive_notes"] = Stats.TotalNotesTaken >= 25, ["five_podcasts"] = Stats.TotalPodcastsAdded >= 5,
            ["ten_podcasts"] = Stats.TotalPodcastsAdded >= 10, ["twentyfive_podcasts"] = Stats.TotalPodcastsAdded >= 25,
            ["three_categories"] = used >= 3, ["six_categories"] = used >= 6,
            ["complete_first"] = Stats.PodcastsCompleted >= 1, ["complete_five"] = Stats.PodcastsCompleted >= 5,
            ["complete_ten"] = Stats.PodcastsCompleted >= 10, ["weekly_goal"] = Stats.WeeklyGoalProgress >= 1,
            ["daily_goal_7"] = Stats.CurrentStreak >= 7, ["level_5"] = Stats.CurrentLevel.Number >= 5,
            ["level_10"] = Stats.CurrentLevel.Number >= 10,
        };
        foreach (var (id, unlock) in checks) if (unlock) UnlockAchievement(id);
    }

    private void UnlockAchievement(string id)
    {
        if (Achievements.FirstOrDefault(a => a.Id == id) is not { IsUnlocked: false } a) return;
        a.IsUnlocked = true; a.UnlockedDate = Clock.Truncate(Now);
        if (!Stats.UnlockedAchievementIds.Contains(id)) Stats.UnlockedAchievementIds.Add(id);
        NewlyUnlockedAchievement = a;
        Moment?.Invoke("Achievement unlocked", $"{a.Title} — {a.Description}");
    }

    private void RestoreAchievementUnlocks()
    {
        var ids = Stats.UnlockedAchievementIds.ToHashSet();
        foreach (var a in Achievements.Where(a => ids.Contains(a.Id))) a.IsUnlocked = true;
    }

    // MARK: Summaries (routed to the Mac)
    public void StoreSummary(PodcastSummary summary)
    {
        var index = Summaries.FindIndex(s => s.PodcastID == summary.PodcastID);
        if (index >= 0) Summaries[index] = summary; else Summaries.Add(summary);
        UnlockAchievement("first_summary");
        SaveData();
    }

    public void ToggleAction(Guid podcastId, Guid actionId)
    {
        HabitLoop.Reflect(Today);
        if (Summary(podcastId) is not { } s || s.ActionPlan.FirstOrDefault(a => a.Id == actionId) is not { } step) return;
        step.IsCompleted = !step.IsCompleted;
        if (s.ActionPlan.Count > 0 && s.ActionPlan.All(a => a.IsCompleted) && !s.ActionPlanXPGranted)
        {
            s.ActionPlanXPGranted = true;
            AwardXP(15, Now);
            UnlockAchievement("first_action_plan");
        }
        SaveData();
    }

    /// Fetches a TranscriptAPI transcript with the user's key when one is set; it travels with the routed job.
    public async Task<TranscriptDocument?> TryFetchTranscript(Podcast podcast, CancellationToken ct)
    {
        if (Store.LoadTranscript(podcast.Id) is { } cached) return cached;
        var key = Secrets.Get(SecretAccounts.TranscriptAPI);
        if (string.IsNullOrWhiteSpace(key)) return null;
        try
        {
            var doc = TranscriptApiClient.Document(podcast.Id, await Transcripts.FetchTranscript(podcast.YoutubeVideoId, key, ct));
            Store.SaveTranscript(doc);
            return doc;
        }
        catch (ProviderException e) { Debug.WriteLine(e.Message); return null; }
    }

    public async Task GenerateSummary(Podcast podcast, TranscriptDocument? transcript = null)
    {
        if (SummaryInFlightFor is not null) return;
        SummaryInFlightFor = podcast.Id; SummaryError = null; SummaryStatus = "Preparing…";
        _summaryCts = new CancellationTokenSource();
        Notify();
        try
        {
            if (transcript is null)
            {
                SummaryStatus = "Fetching the transcript…"; Notify();
                transcript = await TryFetchTranscript(podcast, _summaryCts.Token);
            }
            var summary = await Routing.Generate(podcast, transcript, status => { SummaryStatus = status; Notify(); }, _summaryCts.Token);
            summary.PodcastID = podcast.Id;
            StoreSummary(summary);
            SummaryStatus = "Summary ready";
            Moment?.Invoke("Summary ready", podcast.Title);
        }
        catch (OperationCanceledException) { SummaryError = "Summary generation was cancelled. Your existing summary is unchanged."; }
        catch (Exception e) when (e is SummaryRoutingException or HttpRequestException or SupabaseException or System.Text.Json.JsonException)
        { SummaryError = e is SupabaseException ? "Summary routing is unavailable. Reconnect and try again." : e.Message; }
        finally
        {
            SummaryInFlightFor = null;
            _summaryCts?.Dispose(); _summaryCts = null;
            Notify();
        }
    }

    public void CancelSummary() => _summaryCts?.Cancel();

    public List<QuirkyChatMessage> QuirkyMessages(Guid podcastId) => QuirkyConversations.GetValueOrDefault(podcastId) ?? [];

    public void AppendQuirkyMessage(QuirkyChatMessage message, Guid podcastId)
    {
        if (!QuirkyConversations.TryGetValue(podcastId, out var list)) QuirkyConversations[podcastId] = list = [];
        list.Add(message);
        Store.SaveQuirkyConversations(QuirkyConversations);
        Notify();
    }

    public void ClearQuirkyConversation(Guid podcastId)
    {
        QuirkyConversations[podcastId] = [];
        Store.SaveQuirkyConversations(QuirkyConversations);
        Notify();
    }

    public async Task<QuirkyReply> AskQuirky(Podcast podcast, string question, Action<string> progress, CancellationToken ct)
    {
        var history = QuirkyMessages(podcast.Id).Select(m => (m.Role == "quirky" ? "assistant" : "user", m.Text));
        var request = QuirkyRequest.Create(question, history, Preferences.QuirkyModel, Preferences.QuirkyStyle);
        var owner = Auth.UserId;
        var reply = await Routing.Answer(podcast, request, progress, ct);
        if (Auth.UserId != owner) throw new OperationCanceledException();
        return reply;
    }

    // MARK: Downloads
    public Task<string> Download(Podcast podcast) => Media.Download(podcast.YoutubeVideoId, podcast.CompletedAt);

    // MARK: Brain sources (BrainStore.rebuild: summaries, transcripts, Quirky chats, cited Brain answers)
    public List<BrainSource> BrainSources(IEnumerable<BrainMessage>? brainMessages = null)
    {
        var sources = new List<BrainSource>();
        foreach (var p in Podcasts)
        {
            var summary = Summary(p.Id);
            var transcript = Store.LoadTranscript(p.Id);
            if (summary is null && transcript is null) continue;
            var id = p.Id.ToString("D").ToUpperInvariant();
            void Add(string kind, string text) => sources.AddRange(BrainIndex.Passages($"{id}:{kind}", p.Id, p.Title, kind, text));
            if (summary is not null)
            {
                var parts = new List<string> { summary.Brief };
                parts.AddRange(summary.KeyTopics.Select(t => t.Title + ": " + t.Explanation));
                parts.AddRange(summary.MajorTakeaways.Select(t => t.Title + ": " + t.Explanation));
                foreach (var section in summary.Sections)
                {
                    parts.Add(section.Title);
                    parts.Add(section.Introduction ?? "");
                    parts.AddRange(section.Points.Select(pt => pt.Title + ": " + pt.Explanation));
                }
                parts.AddRange(summary.ActionPlan.Select(a => a.Title + ": " + a.Detail));
                Add("Summary", string.Join("\n", parts));
            }
            if (transcript is not null)
                Add("Transcript", transcript.Segments.Count == 0 ? transcript.Text : string.Join("\n", transcript.Segments.Select(sg => $"[{(int)sg.StartSeconds}s] {sg.Text}")));
            var chat = QuirkyMessages(p.Id);
            if (chat.Count > 0) Add("Chat", string.Join("\n", chat.Select(m => $"{m.Role}: {m.Text}")));
        }
        foreach (var message in brainMessages ?? [])
        {
            if (message.Role != "assistant" || message.Sources.Count == 0) continue;
            var origin = message.Sources[0];
            if (Podcasts.All(p => p.Id != origin.PodcastID)) continue;
            sources.AddRange(BrainIndex.Passages($"brain:{message.Id.ToString("D").ToUpperInvariant()}", origin.PodcastID, "Brain conversation · " + origin.Title, "Chat", message.Text));
        }
        return sources;
    }
}
