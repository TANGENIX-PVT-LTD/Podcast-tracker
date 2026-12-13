using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodTrackio.Core.Models;

namespace PodTrackio.App.Ui;

/// <summary>Port of GoalsView.swift and AchievementsView.swift (LearningProgressView): goals, streak, league, shop, recall and badges.</summary>
public sealed class ProgressView : ViewBase
{
    protected override string Signature() => string.Join("|", S.Stats.TotalXP, S.Stats.WeeklyGoalHours, (int)(S.Stats.WeeklySecondsWatched / 60),
        S.HabitLoop.Gems, S.StreakStatus.Count, S.StreakStatus.Freezes, S.Achievements.Count(a => a.IsUnlocked), S.HabitMessage,
        S.HabitLoop.Reviews.Count, string.Join(",", S.HabitLoop.Reviews.Select(r => r.CompletedStages.Count)));

    protected override UIElement Build()
    {
        var day = S.Today();
        var left = U.V(18, Goals(), Recall(day), Shop(), Achievements());
        var right = U.V(18, Streak(), League(), Badges());
        return U.Page(U.V(22, U.Title("Progress"), U.Columns(left, right)));
    }

    private static UIElement Goals()
    {
        var weekly = new NumberBox { Header = "Weekly goal (hours)", Value = S.Stats.WeeklyGoalHours, Minimum = 0.5, Maximum = 40, SmallChange = 0.5, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, Width = 200 };
        weekly.ValueChanged += (_, e) => { if (double.IsFinite(e.NewValue) && e.NewValue != S.Stats.WeeklyGoalHours) S.SetWeeklyGoal(e.NewValue); };
        var goal = S.HabitSettings.CurrentDailyGoalMinutes;
        return U.Card(U.V(12,
            U.Heading("Goals"),
            U.Text($"Today: {S.TodayWatchedMinutes} of {goal:0} minutes"),
            U.Bar(goal > 0 ? S.TodayWatchedMinutes / goal : 0),
            U.Caption("Your daily goal adapts: it grows after two finished days in a row and holds when you miss."),
            U.Text($"This week: {S.Stats.WeeklySecondsWatched / 3600:0.0} of {S.Stats.WeeklyGoalHours:0.#} hours"),
            U.Bar(S.Stats.WeeklyGoalProgress),
            weekly,
            U.H(24, TodayView.Stat("Total", S.Stats.FormattedTotalTime), TodayView.Stat("Completed", $"{S.Stats.PodcastsCompleted}"),
                TodayView.Stat("Sessions", $"{S.Stats.SessionsCount}"), TodayView.Stat("Notes", $"{S.Stats.TotalNotesTaken}"))));
    }

    private static UIElement Streak()
    {
        var streak = S.StreakStatus;
        return U.Card(U.V(8, U.Caption("STREAK"), U.Text($"{streak.Count} days", 24, true),
            U.Caption($"Longest {S.Stats.LongestStreak} days · {streak.Freezes} freeze{(streak.Freezes == 1 ? "" : "s")} ready" + (streak.FrozenDays.Count > 0 ? $" · {streak.FrozenDays.Count} day(s) protected by freezes" : ""))));
    }

    private static UIElement League()
    {
        var league = S.League;
        var panel = U.V(8, U.Caption("WEEKLY LEAGUE"), U.Text(league.Title, 22, true),
            U.Bar(league.TargetMinutes > 0 ? league.Minutes / league.TargetMinutes : 0),
            U.Caption($"{league.Minutes:0} of {league.TargetMinutes:0} minutes on {league.ActiveDays} days to promote"));
        foreach (var (week, minutes) in league.History.TakeLast(4)) panel.Children.Add(U.Caption($"{week}: {minutes:0} min"));
        return U.Card(panel);
    }

    private static UIElement Shop()
    {
        var gems = S.HabitLoop.Gems;
        var wager = S.HabitLoop.ActiveWager(S.Today());
        var panel = U.V(10, U.Heading($"Gems · {gems}"),
            U.H(10,
                U.Button("Refill freeze · 100", () => _ = S.PurchaseHabitItem("freeze"), glyph: "").With(b => b.IsEnabled = gems >= 100),
                U.Button("7-day promise · 20", () => _ = S.PurchaseHabitItem("wager"), glyph: "").With(b => b.IsEnabled = gems >= 20 && wager is null)),
            U.Caption(wager is null ? "A seven-day promise stakes 20 gems and pays 40 back after seven learning days." : "Your seven-day promise is running."));
        if (S.HabitMessage is { } message) panel.Children.Add(U.Info(message));
        return U.Card(panel);
    }

    private static UIElement Recall(string day)
    {
        var due = S.HabitLoop.Reviews.Select(r => (Review: r, Stage: r.DueStage(day))).Where(x => x.Stage is not null && x.Review.Questions.Count > 0).ToList();
        if (due.Count == 0) return new Border();
        var panel = U.V(12, U.Heading("Recall review"), U.Caption("Spaced reviews on days 0, 1, 3 and 7 keep what you learned."));
        var (review, stage) = due[0];
        var title = S.Podcasts.FirstOrDefault(p => p.Id == review.PodcastID)?.Title ?? "Episode";
        panel.Children.Add(U.Text(title, 15, true));
        var choices = new List<RadioButtons>();
        foreach (var q in review.Questions.Take(3))
        {
            var radios = new RadioButtons { Header = q.Question, ItemsSource = q.Choices };
            choices.Add(radios);
            panel.Children.Add(radios);
        }
        panel.Children.Add(U.Button("Check answers", () =>
        {
            var correct = review.Questions.Take(3).Zip(choices).Count(x => x.Second.SelectedIndex == x.First.Answer);
            S.FinishRecall(review.Id, stage!.Value, correct);
        }, primary: true));
        return U.Card(panel);
    }

    private static UIElement Badges()
    {
        var badges = S.HabitLoop.Badges;
        var panel = U.V(8, U.Heading("Badges"));
        if (badges.Count == 0) panel.Children.Add(U.Caption("Milestone badges appear at 3, 7, 14, 30, 50, 100 and 365 days."));
        foreach (var b in badges.Take(8)) panel.Children.Add(U.Text($"🏅 {b.Detail} · {b.Day}", 13));
        return U.Card(panel);
    }

    private static UIElement Achievements()
    {
        var unlocked = S.Achievements.Count(a => a.IsUnlocked);
        var panel = U.V(14, U.Heading($"Achievements · {unlocked} of {S.Achievements.Count}"));
        foreach (var category in Achievement.Categories)
        {
            var items = S.Achievements.Where(a => a.Category == category).ToList();
            if (items.Count == 0) continue;
            panel.Children.Add(U.Caption(category.ToUpperInvariant()));
            var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 250, ItemHeight = 86 };
            foreach (var a in items)
                grid.Children.Add(new Border
                {
                    Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(12), CornerRadius = new CornerRadius(12), Opacity = a.IsUnlocked ? 1 : 0.5,
                    Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"],
                    Child = U.V(3, U.Text((a.IsUnlocked ? "★ " : "☆ ") + a.Title, 14, true, wrap: false), U.Caption(a.Description), U.Caption($"+{a.XpReward} XP")),
                });
            panel.Children.Add(grid);
        }
        return U.Card(panel);
    }
}
