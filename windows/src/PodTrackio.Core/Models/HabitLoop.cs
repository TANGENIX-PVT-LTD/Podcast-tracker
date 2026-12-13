using System.Text.Json.Serialization;

namespace PodTrackio.Core.Models;

/// <summary>Port of PlaybackCreditTracker: credits only real, forward playback.</summary>
public sealed class PlaybackCreditTracker
{
    private double? _lastPosition;
    private double? _lastTime;

    public void Reset() { _lastPosition = null; _lastTime = null; }
    public void Begin(double position, double uptime) { _lastPosition = position; _lastTime = uptime; }

    public double Sample(double position, bool playing, double uptime)
    {
        var previous = _lastPosition; var time = _lastTime;
        _lastPosition = position; _lastTime = uptime;
        if (!playing || !double.IsFinite(position) || previous is null || time is null) return 0;
        var elapsed = uptime - time.Value;
        var advance = position - previous.Value;
        if (elapsed <= 0 || elapsed > 10 || advance <= 0 || advance > elapsed * 4 + 0.25) return 0;
        return elapsed;
    }
}

public sealed class HabitEvent
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("day")] public string Day { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("value")] public double Value { get; set; }
    [JsonPropertyName("detail")] public string Detail { get; set; } = "";

    public HabitEvent() { }
    public HabitEvent(string id, string day, string kind, double value = 0, string detail = "")
    { Id = id; Day = day; Kind = kind; Value = value; Detail = detail; }
    public HabitEvent Clone() => (HabitEvent)MemberwiseClone();
}

public sealed class RecallQuestion
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("question")] public string Question { get; set; } = "";
    [JsonPropertyName("choices")] public List<string> Choices { get; set; } = [];
    [JsonPropertyName("answer")] public int Answer { get; set; }
    [JsonPropertyName("explanation")] public string Explanation { get; set; } = "";
    [JsonPropertyName("evidence")] public string Evidence { get; set; } = "";
}

public sealed class RecallReview
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("podcastID")] public Guid PodcastID { get; set; }
    [JsonPropertyName("transcriptDigest")] public string TranscriptDigest { get; set; } = "";
    [JsonPropertyName("questions")] public List<RecallQuestion> Questions { get; set; } = [];
    [JsonPropertyName("createdDay")] public string CreatedDay { get; set; } = "";
    [JsonPropertyName("completedStages")] public HashSet<int> CompletedStages { get; set; } = [];

    public int? DueStage(string day)
    {
        if (LearningCalendar.Date(CreatedDay) is not { } start || LearningCalendar.Date(day) is not { } date) return null;
        var days = (int)(date - start).TotalDays;
        foreach (var stage in new[] { 0, 1, 3, 7 }) if (days >= stage && !CompletedStages.Contains(stage)) return stage;
        return null;
    }
}

public sealed class HabitReminderExposure
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("day")] public string Day { get; set; } = "";
    [JsonPropertyName("template")] public int Template { get; set; }
    [JsonPropertyName("fireTime")] public DateTimeOffset FireTime { get; set; }
    [JsonPropertyName("baselineSeconds")] public double BaselineSeconds { get; set; }
    [JsonPropertyName("completed")] public bool Completed { get; set; }
}

public sealed record HabitLeague(int Tier, double TargetMinutes, double Minutes, int ActiveDays, List<(string Week, double Minutes)> History)
{
    public static readonly string[] Titles = ["Bronze", "Silver", "Gold", "Platinum", "Diamond"];
    public string Title => Titles[Math.Min(4, Math.Max(0, Tier))];
}

public sealed record StreakStatus(int Count, int Freezes, HashSet<string> FrozenDays);

/// <summary>
/// Port of Models/HabitLoop.swift. Event IDs, kinds and arithmetic are identical so the ledger
/// merges with the macOS, iOS and Android copies through `sync_habit_loop`.
/// </summary>
public sealed class HabitLoop
{
    [JsonPropertyName("ownerID")] public string? OwnerID { get; set; }
    [JsonPropertyName("startedDay")] public string StartedDay { get; set; } = LearningCalendar.DateKey(Clock.Now());
    [JsonPropertyName("deviceID")] public string DeviceID { get; set; } = Guid.NewGuid().ToString("D").ToUpperInvariant();
    [JsonPropertyName("legacyXP")] public int LegacyXP { get; set; }
    [JsonPropertyName("events")] public List<HabitEvent> Events { get; set; } = [];
    [JsonPropertyName("reviews")] public List<RecallReview> Reviews { get; set; } = [];
    [JsonPropertyName("lastOpenedAt")] public DateTimeOffset? LastOpenedAt { get; set; }
    [JsonPropertyName("soundsEnabled")] public bool SoundsEnabled { get; set; } = true;
    [JsonPropertyName("hapticsEnabled")] public bool HapticsEnabled { get; set; } = true;
    [JsonPropertyName("reminderHistory")] public List<HabitReminderExposure> ReminderHistory { get; set; } = [];

    [JsonIgnore]
    public int RewardXP
    {
        get
        {
            var ordinary = Events.Where(e => e.Kind == "xp" && !e.Id.StartsWith("boost-xp/")).Sum(e => (int)e.Value);
            var allocation = BoostAllocation().ByDay;
            var bonus = Events.Where(e => e.Kind == "xp" && e.Id.StartsWith("boost-xp/")).GroupBy(e => e.Day)
                .Sum(g => Math.Min(g.Count(), (int)(allocation.GetValueOrDefault(g.Key) / 60)));
            return ordinary + bonus;
        }
    }

    [JsonIgnore] public int Gems => Math.Max(0, Events.Where(e => e.Kind is "gems" or "spend").Sum(e => (int)e.Value));
    [JsonIgnore] public List<HabitEvent> Badges => Events.Where(e => e.Kind == "badge").OrderByDescending(e => e.Day, StringComparer.Ordinal).ToList();
    [JsonIgnore] public double BoostSeconds => BoostAllocation().Remaining;

    private (Dictionary<string, double> ByDay, double Remaining) BoostAllocation()
    {
        var grants = Events.Where(e => e.Kind == "boost").GroupBy(e => e.Day).ToDictionary(g => g.Key, g => g.Sum(e => e.Value));
        var uses = Events.Where(e => e.Kind == "boost-use").GroupBy(e => e.Day).ToDictionary(g => g.Key, g => g.Sum(e => e.Value));
        double balance = 0; var byDay = new Dictionary<string, double>();
        foreach (var day in grants.Keys.Union(uses.Keys).OrderBy(d => d, StringComparer.Ordinal))
        {
            balance += grants.GetValueOrDefault(day);
            var credit = Math.Min(balance, uses.GetValueOrDefault(day));
            byDay[day] = credit; balance -= credit;
        }
        return (byDay, balance);
    }

    public double LearnedSeconds(string day) => Events.Where(e => e.Kind == "playback" && e.Day == day).Sum(e => e.Value);
    public double LocalSeconds(string day) => Events.FirstOrDefault(e => e.Id == $"playback/{DeviceID}/{day}")?.Value ?? 0;
    public bool Has(string id) => Events.Any(e => e.Id == id);
    public int QuestCount(string day) => Enumerable.Range(1, 3).Count(n => Has($"quest/{day}/{n}/xp"));

    public double GoalSeconds(string day, double fallback) =>
        Events.FirstOrDefault(e => e.Id == $"adaptive-goal/{day}")?.Value ?? Events.FirstOrDefault(e => e.Id == $"goal/{day}")?.Value ?? fallback;

    /// A dated receipt freezes the target; only completed days advance the next level.
    public double PrepareDailyGoal(string day)
    {
        if (Events.FirstOrDefault(e => e.Id == $"adaptive-goal/{day}") is { } goal) return goal.Value / 60;
        var completed = Events.Count(e => e.Id.StartsWith("adaptive-goal/") && string.CompareOrdinal(e.Day, day) < 0 && LearnedSeconds(e.Day) >= e.Value);
        var minutes = Math.Min(60, 5 + (double)(completed / 2));
        Insert(new HabitEvent($"adaptive-goal/{day}", day, "goal", minutes * 60, "daily-v2"));
        return minutes;
    }

    public bool CompletedGoal(string day) => LearnedSeconds(day) >= GoalSeconds(day, 300);

    public bool Insert(HabitEvent e)
    {
        if (Has(e.Id) || !double.IsFinite(e.Value)) return false;
        Events.Add(e);
        return true;
    }

    public void Record(double seconds, string day, double goalMinutes)
    {
        if (!double.IsFinite(seconds) || seconds <= 0 || seconds > 10) return;
        Insert(new HabitEvent($"goal/{day}", day, "goal", Math.Max(5, goalMinutes) * 60));
        var id = $"playback/{DeviceID}/{day}";
        if (Events.FirstOrDefault(e => e.Id == id) is { } playback) playback.Value += seconds;
        else Events.Add(new HabitEvent(id, day, "playback", seconds));
        var boost = Math.Min(seconds, BoostSeconds);
        if (boost > 0)
        {
            var boostId = $"boost-use/{DeviceID}/{day}";
            if (Events.FirstOrDefault(e => e.Id == boostId) is { } use) use.Value += boost;
            else Events.Add(new HabitEvent(boostId, day, "boost-use", boost));
        }
    }

    public void Reflect(string day) => Insert(new HabitEvent($"reflection/{day}", day, "reflection"));

    public List<string> Reconcile(List<DailyLearningActivity> activities, double goalMinutes, DateTimeOffset now, int chestRoll)
    {
        var day = LearningCalendar.DateKey(now);
        var wins = new List<string>();
        var seconds = LearnedSeconds(day);
        var minutes = (int)(seconds / 60);
        for (var m = 1; m <= minutes; m++) Insert(new HabitEvent($"minute/{day}/{m}", day, "xp", 1));
        var bonusMinutes = (int)(Events.Where(e => e.Kind == "boost-use" && e.Day == day).Sum(e => e.Value) / 60);
        for (var m = 1; m <= bonusMinutes; m++) Insert(new HabitEvent($"boost-xp/{day}/{m}", day, "xp", 1));
        var target = GoalSeconds(day, goalMinutes * 60);
        foreach (var (number, achieved) in new[] { (1, seconds >= 300), (2, seconds >= target), (3, Has($"reflection/{day}")) })
        {
            if (!achieved) continue;
            if (Insert(new HabitEvent($"quest/{day}/{number}/xp", day, "xp", 10)))
            {
                Insert(new HabitEvent($"quest/{day}/{number}/gems", day, "gems", 5));
                wins.Add("Quest complete · +10 XP · +5 gems");
            }
        }
        if (QuestCount(day) == 3 && !Has($"chest/{day}"))
        {
            var roll = Math.Min(99, Math.Max(0, chestRoll));
            var reward = roll < 60 ? 5 : roll < 90 ? 10 : 20;
            Insert(new HabitEvent($"chest/{day}", day, "gems", reward));
            Insert(new HabitEvent($"boost/{day}", day, "boost", 900));
            wins.Add($"Daily chest · {reward} gems · 15-minute XP boost");
        }
        var status = Streak(activities, now);
        foreach (var milestone in new[] { 3, 7, 14, 30, 50, 100, 365 })
        {
            if (seconds >= target && status.Count >= milestone &&
                Insert(new HabitEvent($"milestone/{milestone}", day, "badge", milestone, $"{milestone}-day streak")))
                wins.Add($"{milestone}-day streak protected");
        }
        var week = WeekStart(now);
        var weekKey = LearningCalendar.DateKey(week);
        var weekDays = LearningDays(activities).Count(d => Cmp(d, weekKey) >= 0 && Cmp(d, day) <= 0 && Cmp(d, StartedDay) >= 0);
        if (weekDays >= 5) Insert(new HabitEvent($"weekly/{weekKey}", day, "badge", 0, $"Five-day week · {weekKey}"));
        var month = day[..7];
        if (Events.Count(e => e.Id.StartsWith($"quest/{month}") && e.Kind == "xp") >= 20)
            Insert(new HabitEvent($"monthly/{month}", day, "badge", 0, $"20-quest month · {month}"));
        if (ActiveWager(day) is { } wager && LearningCalendar.Date(wager.Day) is { } wStart)
        {
            var endKey = LearningCalendar.DateKey(wStart.AddDays(6));
            var learned = LearningDays(activities);
            if (Cmp(day, endKey) >= 0 && Enumerable.Range(0, 7).All(o => learned.Contains(LearningCalendar.DateKey(wStart.AddDays(o)))))
            {
                if (Insert(new HabitEvent($"wager-reward/{wager.Day}", day, "gems", 40))) wins.Add("Seven promises kept · +40 gems");
            }
        }
        var firstWeek = Events.Where(e => e.Kind == "league-target").Select(e => e.Day).OrderBy(d => d, StringComparer.Ordinal).FirstOrDefault();
        var targetWeek = (firstWeek is not null ? LearningCalendar.Date(firstWeek) : null) ?? week;
        while (targetWeek <= week)
        {
            var targetKey = LearningCalendar.DateKey(targetWeek);
            if (!Has($"league-target/{targetKey}"))
            {
                var previousGoal = Events.Where(e => e.Kind == "goal" && Cmp(e.Day, targetKey) < 0)
                    .OrderBy(e => e.Day, StringComparer.Ordinal).LastOrDefault()?.Value;
                var daily = targetWeek == week ? goalMinutes : previousGoal is { } g ? g / 60 : goalMinutes;
                var history = PreviousWeeks(activities, targetWeek).Select(h => h.Minutes).OrderBy(v => v).ToList();
                var median = (history[1] + history[2]) / 2;
                Insert(new HabitEvent($"league-target/{targetKey}", targetKey, "league-target", Math.Max(daily * 5, median)));
            }
            targetWeek = targetWeek.AddDays(7);
        }
        foreach (var t in Events.Where(e => e.Kind == "league-target" && Cmp(e.Day, weekKey) < 0).ToList())
        {
            if (LearningCalendar.Date(t.Day) is not { } start) continue;
            var endKey = LearningCalendar.DateKey(start.AddDays(7));
            var days = LearningDays(activities).Count(d => Cmp(d, t.Day) >= 0 && Cmp(d, endKey) < 0);
            var total = ActivityMinutes(activities, t.Day, endKey);
            double change = total >= t.Value && days >= 5 ? 1.0 : total >= t.Value * 0.6 ? 0 : -1;
            var id = $"league-result/{t.Day}";
            if (Events.FirstOrDefault(e => e.Id == id) is { } existing) existing.Value = change;
            else Insert(new HabitEvent(id, t.Day, "league-result", change));
        }
        return wins;
    }

    private static int Cmp(string a, string b) => string.CompareOrdinal(a, b);

    private Dictionary<string, double> PlaybackByDay() =>
        Events.Where(e => e.Kind == "playback").GroupBy(e => e.Day).ToDictionary(g => g.Key, g => g.Sum(e => e.Value));

    public HashSet<string> LearningDays(List<DailyLearningActivity> activities)
    {
        var adaptiveDays = Events.Where(e => e.Id.StartsWith("adaptive-goal/")).Select(e => e.Day).ToHashSet();
        var result = activities.Where(a => !adaptiveDays.Contains(a.DateKey) && a.QualifiesForStreak).Select(a => a.DateKey).ToHashSet();
        foreach (var (key, value) in PlaybackByDay())
            if (value >= (adaptiveDays.Contains(key) ? GoalSeconds(key, 300) : 300)) result.Add(key);
        return result;
    }

    public StreakStatus Streak(List<DailyLearningActivity> activities, DateTimeOffset now)
    {
        var learned = LearningDays(activities);
        var today = LearningCalendar.DateKey(now);
        int freezes = 2, count = 0, activeDays = 0;
        var frozen = new HashSet<string>();
        var refills = Events.Where(e => e.Kind == "freeze-refill").GroupBy(e => e.Day).ToDictionary(g => g.Key, g => g.Count());
        var first = learned.OrderBy(d => d, StringComparer.Ordinal).FirstOrDefault();
        if (first is null || LearningCalendar.Date(first) is not { } cursor) return new(0, 2, []);
        var nowLocal = now.LocalDateTime;
        while (cursor <= nowLocal)
        {
            var key = LearningCalendar.DateKey(cursor);
            if (Cmp(key, StartedDay) >= 0) freezes = Math.Min(2, freezes + refills.GetValueOrDefault(key));
            if (learned.Contains(key))
            {
                count++;
                if (Cmp(key, StartedDay) >= 0)
                {
                    activeDays++;
                    if (activeDays % 7 == 0) freezes = Math.Min(2, freezes + 1);
                }
            }
            else if (Cmp(key, today) < 0)
            {
                if (Cmp(key, StartedDay) >= 0 && count > 0 && freezes > 0) { freezes--; frozen.Add(key); }
                else count = 0;
            }
            cursor = cursor.AddDays(1);
        }
        return new(count, freezes, frozen);
    }

    public HabitEvent? ActiveWager(string day) =>
        Events.Where(e => e.Kind == "wager" && Cmp(e.Day, day) <= 0 && !Has($"wager-reward/{e.Day}"))
            .OrderBy(e => e.Day, StringComparer.Ordinal).LastOrDefault();

    public HabitLeague League(List<DailyLearningActivity> activities, DateTimeOffset now)
    {
        var start = WeekStart(now);
        var key = LearningCalendar.DateKey(start);
        var endKey = LearningCalendar.DateKey(start.AddDays(7));
        var tier = Events.Where(e => e.Kind == "league-result").OrderBy(e => e.Day, StringComparer.Ordinal)
            .Aggregate(0, (acc, e) => Math.Min(4, Math.Max(0, acc + (int)e.Value)));
        return new HabitLeague(tier, Events.FirstOrDefault(e => e.Id == $"league-target/{key}")?.Value ?? 75,
            ActivityMinutes(activities, key, endKey),
            LearningDays(activities).Count(d => Cmp(d, key) >= 0 && Cmp(d, endKey) < 0),
            PreviousWeeks(activities, start));
    }

    public double ActivityMinutes(List<DailyLearningActivity> activities, string start, string end)
    {
        var totals = new Dictionary<string, double>();
        foreach (var a in activities) totals[a.DateKey] = Math.Max(totals.GetValueOrDefault(a.DateKey), a.WatchedSeconds);
        foreach (var (key, seconds) in PlaybackByDay()) totals[key] = Math.Max(totals.GetValueOrDefault(key), seconds);
        return totals.Where(t => Cmp(t.Key, start) >= 0 && Cmp(t.Key, end) < 0).Sum(t => t.Value) / 60;
    }

    private List<(string Week, double Minutes)> PreviousWeeks(List<DailyLearningActivity> activities, DateTime start) =>
        Enumerable.Range(1, 4).Select(offset =>
        {
            var from = start.AddDays(-7 * offset);
            var key = LearningCalendar.DateKey(from);
            return (key, ActivityMinutes(activities, key, LearningCalendar.DateKey(from.AddDays(7))));
        }).ToList();

    /// Monday-based week start of the learning date, at 03:00 local.
    public static DateTime WeekStart(DateTimeOffset now)
    {
        var learning = LearningCalendar.LearningDate(now).Date;
        var diff = ((int)learning.DayOfWeek + 6) % 7;
        return DateTime.SpecifyKind(learning.AddDays(-diff).AddHours(LearningCalendar.DayStartHour), DateTimeKind.Local);
    }

    /// HabitLoop.merge: playback and boost-use keep the larger value, other kinds take the remote copy.
    public void Merge(IEnumerable<HabitEvent> remote)
    {
        var byId = new Dictionary<string, HabitEvent>();
        foreach (var e in Events)
            byId[e.Id] = byId.TryGetValue(e.Id, out var a) && a.Value >= e.Value ? a : e;
        foreach (var item in remote)
        {
            if (!double.IsFinite(item.Value)) continue;
            if (byId.TryGetValue(item.Id, out var old) && item.Kind is "playback" or "boost-use")
                byId[item.Id] = old.Value >= item.Value ? old : item;
            else byId[item.Id] = item;
        }
        Events = byId.Values.OrderBy(e => e.Id, StringComparer.Ordinal).ToList();
    }
}
