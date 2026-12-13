using System.Text.Json.Serialization;

namespace PodTrackio.Core.Models;

/// <summary>Port of Models/UserStats.swift.</summary>
public sealed class UserStats
{
    [JsonPropertyName("id")] public string Id { get; set; } = "default";
    [JsonPropertyName("totalSecondsWatched")] public double TotalSecondsWatched { get; set; }
    [JsonPropertyName("currentStreak")] public int CurrentStreak { get; set; }
    [JsonPropertyName("longestStreak")] public int LongestStreak { get; set; }
    [JsonPropertyName("lastActiveDate")] public DateTimeOffset? LastActiveDate { get; set; }
    [JsonPropertyName("totalXP")] public int TotalXP { get; set; }
    [JsonPropertyName("weeklyGoalHours")] public double WeeklyGoalHours { get; set; } = 5.0;
    [JsonPropertyName("dailyGoalMinutes")] public double DailyGoalMinutes { get; set; } = 30.0;
    [JsonPropertyName("weeklySecondsWatched")] public double WeeklySecondsWatched { get; set; }
    [JsonPropertyName("dailySecondsWatched")] public double DailySecondsWatched { get; set; }
    [JsonPropertyName("weekStartDate")] public DateTimeOffset? WeekStartDate { get; set; }
    [JsonPropertyName("dayStartDate")] public DateTimeOffset? DayStartDate { get; set; }
    [JsonPropertyName("unlockedAchievementIds")] public List<string> UnlockedAchievementIds { get; set; } = [];
    [JsonPropertyName("podcastsCompleted")] public int PodcastsCompleted { get; set; }
    [JsonPropertyName("totalNotesTaken")] public int TotalNotesTaken { get; set; }
    [JsonPropertyName("totalPodcastsAdded")] public int TotalPodcastsAdded { get; set; }
    [JsonPropertyName("sessionsCount")] public int SessionsCount { get; set; }
    [JsonPropertyName("longestSessionSeconds")] public double LongestSessionSeconds { get; set; }

    [JsonIgnore] public double TotalHoursWatched => TotalSecondsWatched / 3600.0;
    [JsonIgnore] public double WeeklyGoalProgress => WeeklyGoalHours * 3600 > 0 ? Math.Min(WeeklySecondsWatched / (WeeklyGoalHours * 3600), 1) : 0;
    [JsonIgnore] public double DailyGoalProgress => DailyGoalMinutes * 60 > 0 ? Math.Min(DailySecondsWatched / (DailyGoalMinutes * 60), 1) : 0;
    [JsonIgnore] public string FormattedTotalTime => $"{(int)TotalSecondsWatched / 3600}h {(int)TotalSecondsWatched % 3600 / 60}m";
    [JsonIgnore] public Level CurrentLevel => Level.ForXP(TotalXP);
    [JsonIgnore] public int XpForCurrentLevel => TotalXP - CurrentLevel.MinXP;
    [JsonIgnore] public double LevelProgress => CurrentLevel.XpToNext > 0 ? (double)XpForCurrentLevel / CurrentLevel.XpToNext : 1.0;

    public UserStats Clone()
    {
        var copy = (UserStats)MemberwiseClone();
        copy.UnlockedAchievementIds = [.. UnlockedAchievementIds];
        return copy;
    }

    public void ResetDailyIfNeeded(DateTimeOffset now)
    {
        if (DayStartDate is { } start && start.LocalDateTime.Date != now.LocalDateTime.Date) { DailySecondsWatched = 0; DayStartDate = now; }
        else if (DayStartDate is null) DayStartDate = now;
    }

    public void ResetWeeklyIfNeeded(DateTimeOffset now)
    {
        var weekStart = StartOfWeek(now);
        if (WeekStartDate is { } start)
        {
            if ((now - start).TotalDays >= 7) { WeeklySecondsWatched = 0; WeekStartDate = weekStart; }
        }
        else WeekStartDate = weekStart;
    }

    private static DateTimeOffset StartOfWeek(DateTimeOffset now)
    {
        var local = now.LocalDateTime.Date;
        var diff = ((int)local.DayOfWeek + 6) % 7;
        return new DateTimeOffset(local.AddDays(-diff));
    }

    public void UpdateStreak(DateTimeOffset now)
    {
        var today = now.LocalDateTime.Date;
        if (LastActiveDate is { } last)
        {
            var lastDay = last.LocalDateTime.Date;
            if (lastDay == today) return;
            CurrentStreak = lastDay == today.AddDays(-1) ? CurrentStreak + 1 : 1;
        }
        else CurrentStreak = 1;
        LongestStreak = Math.Max(LongestStreak, CurrentStreak);
        LastActiveDate = now;
    }
}

public sealed record Level(int Number, string Title, int MinXP, int XpToNext, string IconName, string TierBadge)
{
    public static readonly IReadOnlyList<Level> Levels =
    [
        new(1, "Newcomer", 0, 100, "sparkles", "Tier I"),
        new(2, "Listener", 100, 200, "headphones", "Tier II"),
        new(3, "Enthusiast", 300, 300, "books.vertical.fill", "Tier III"),
        new(4, "Scholar", 600, 400, "graduationcap.fill", "Tier IV"),
        new(5, "Expert", 1000, 500, "star.circle.fill", "Tier V"),
        new(6, "Guru", 1500, 1000, "brain.head.profile", "Tier VI"),
        new(7, "Master", 2500, 1500, "crown.fill", "Tier VII"),
        new(8, "Sage", 4000, 2000, "sparkle.magnifyingglass", "Tier VIII"),
        new(9, "Legend", 6000, 4000, "diamond.fill", "Tier IX"),
        new(10, "Grandmaster", 10000, 0, "trophy.fill", "Tier X"),
    ];

    public static Level ForXP(int xp) => Levels.Reverse().FirstOrDefault(l => xp >= l.MinXP) ?? Levels[0];
}

/// <summary>Port of Models/Achievement.swift.</summary>
public sealed class Achievement
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("iconName")] public string IconName { get; set; } = "";
    [JsonPropertyName("xpReward")] public int XpReward { get; set; }
    [JsonPropertyName("category")] public string Category { get; set; } = "Listening";
    [JsonPropertyName("isUnlocked")] public bool IsUnlocked { get; set; }
    [JsonPropertyName("unlockedDate")] public DateTimeOffset? UnlockedDate { get; set; }

    private static Achievement A(string id, string title, string description, string icon, int xp, string category) =>
        new() { Id = id, Title = title, Description = description, IconName = icon, XpReward = xp, Category = category };

    public static readonly string[] Categories = ["Listening", "Streak", "Notes", "Explorer", "Mastery", "Social", "Milestone"];

    public static List<Achievement> All() =>
    [
        A("first_listen", "First Steps", "Watch your first podcast", "play.circle.fill", 10, "Listening"),
        A("one_hour", "Hour Power", "Watch 1 hour of podcasts", "clock.fill", 25, "Listening"),
        A("five_hours", "Deep Diver", "Watch 5 hours of podcasts", "waveform", 50, "Listening"),
        A("ten_hours", "Knowledge Seeker", "Watch 10 hours of podcasts", "lightbulb.fill", 100, "Listening"),
        A("twentyfive_hours", "Marathon Listener", "Watch 25 hours of podcasts", "flame.fill", 200, "Listening"),
        A("fifty_hours", "Podcast Warrior", "Watch 50 hours of podcasts", "shield.fill", 500, "Listening"),
        A("hundred_hours", "Century Club", "Watch 100 hours of podcasts", "star.circle.fill", 1000, "Listening"),
        A("streak_3", "Getting Started", "Maintain a 3-day streak", "flame", 30, "Streak"),
        A("streak_7", "Week Warrior", "Maintain a 7-day streak", "flame.fill", 75, "Streak"),
        A("streak_14", "Fortnight Focus", "Maintain a 14-day streak", "bolt.fill", 150, "Streak"),
        A("streak_30", "Monthly Master", "Maintain a 30-day streak", "crown.fill", 300, "Streak"),
        A("streak_100", "Unstoppable", "Maintain a 100-day streak", "trophy.fill", 1000, "Streak"),
        A("first_note", "Scribbler", "Write your first note", "pencil", 10, "Notes"),
        A("ten_notes", "Note Taker", "Write notes for 10 podcasts", "doc.text.fill", 50, "Notes"),
        A("twentyfive_notes", "Studious Scholar", "Write notes for 25 podcasts", "book.fill", 150, "Notes"),
        A("five_podcasts", "Explorer", "Add 5 podcasts to your library", "safari.fill", 25, "Explorer"),
        A("ten_podcasts", "Curator", "Add 10 podcasts to your library", "square.grid.3x3.fill", 50, "Explorer"),
        A("twentyfive_podcasts", "Collector", "Add 25 podcasts to your library", "rectangle.stack.fill", 100, "Explorer"),
        A("three_categories", "Diverse Thinker", "Watch podcasts in 3 different categories", "paintpalette.fill", 50, "Explorer"),
        A("six_categories", "Renaissance Mind", "Learn across 6 different categories", "globe", 150, "Explorer"),
        A("complete_first", "Completionist", "Finish watching a podcast", "checkmark.circle.fill", 20, "Mastery"),
        A("complete_five", "Achiever", "Finish watching 5 podcasts", "medal.fill", 100, "Mastery"),
        A("complete_ten", "Dedicated Learner", "Finish watching 10 podcasts", "star.fill", 200, "Mastery"),
        A("weekly_goal", "Goal Crusher", "Complete your weekly goal", "target", 75, "Mastery"),
        A("daily_goal_7", "Consistency King", "Hit your daily goal 7 days in a row", "repeat.circle.fill", 200, "Mastery"),
        A("first_summary", "Distilled", "Generate your first learning summary", "text.alignleft", 0, "Mastery"),
        A("first_action_plan", "Applied Learning", "Complete an episode action plan", "checklist.checked", 0, "Mastery"),
        A("level_5", "Rising Star", "Reach Level 5", "sparkles", 100, "Milestone"),
        A("level_10", "Transcendence", "Reach Level 10", "sun.max.fill", 500, "Milestone"),
    ];

    /// ProgressionEngine.migrateAchievements: current definitions, saved unlock state.
    public static List<Achievement> Migrate(IEnumerable<Achievement> saved)
    {
        var byId = saved.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
        return All().Select(def =>
        {
            if (byId.TryGetValue(def.Id, out var old)) { def.IsUnlocked = old.IsUnlocked; def.UnlockedDate = old.UnlockedDate; }
            return def;
        }).ToList();
    }
}

public static class ProgressionEngine
{
    public static int AwardNewTrackedMinutes(DailyLearningActivity activity)
    {
        var completed = (int)(activity.WatchedSeconds / 60);
        if (completed <= activity.XpAwardedMinutes) return 0;
        var reward = completed - activity.XpAwardedMinutes;
        activity.XpAwardedMinutes = completed;
        activity.XpEarned += reward;
        return reward;
    }
}
