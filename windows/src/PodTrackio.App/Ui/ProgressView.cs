using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodTrackio.Core;
using PodTrackio.Core.Models;
using Windows.UI;

namespace PodTrackio.App.Ui;

/// <summary>Port of GoalsView.swift (LearningProgressView) and AchievementsView.swift.</summary>
public sealed class ProgressView : ViewBase
{
    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime _selected = DateTime.Today;

    protected override string Signature() => string.Join("|", S.Stats.TotalXP, S.Stats.WeeklyGoalHours, (int)(S.Stats.WeeklySecondsWatched / 60),
        S.HabitLoop.Gems, S.StreakStatus.Count, S.StreakStatus.Freezes, S.Achievements.Count(a => a.IsUnlocked), S.HabitMessage, S.Activities.Count,
        S.HabitLoop.Reviews.Count, string.Join(",", S.HabitLoop.Reviews.Select(r => r.CompletedStages.Count)), S.TodayWatchedMinutes, U.Dark,
        string.Join(",", S.Podcasts.Select(p => p.ScheduledAt)));

    protected override UIElement Build()
    {
        var day = S.Today();
        var hero = new Grid { ColumnSpacing = 18 };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hero.Children.Add(TodayView.StreakHero().With(t => ((Button)t).VerticalAlignment = VerticalAlignment.Top));
        var cards = U.V(18, TodayView.LevelCard(), TodayView.LeagueCard());
        Grid.SetColumn(cards, 1);
        hero.Children.Add(cards);
        return U.Page(U.V(26,
            U.V(5, U.Title("Your progress"), U.Text("Minutes first. XP and levels are supporting signals.", 14, secondary: true)),
            hero,
            Calendar(),
            Goals(),
            Recall(day),
            U.Columns(Shop(), Badges(), 380),
            Achievements()), 1080);
    }

    // MARK: Calendar

    private UIElement Calendar()
    {
        var learned = S.HabitLoop.LearningDays(S.Activities);
        var frozen = S.StreakStatus.FrozenDays;
        var scheduled = S.Podcasts.Where(p => p.ScheduledAt is not null).Select(p => p.ScheduledAt!.Value.LocalDateTime.Date).ToHashSet();
        var header = U.Row(U.Strong(_month.ToString("MMMM yyyy"), 22),
            U.Chunky("", () => { _month = _month.AddMonths(-1); Render(); }, Chunk.Secondary, glyph: "").With(b => U.AutomationName(b, "Previous month")),
            U.Chunky("Today", () => { _month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1); _selected = DateTime.Today; Render(); }, Chunk.Secondary),
            U.Chunky("", () => { _month = _month.AddMonths(1); Render(); }, Chunk.Secondary, glyph: "").With(b => U.AutomationName(b, "Next month")));

        var grid = new Grid { RowSpacing = 6, ColumnSpacing = 5 };
        for (var c = 0; c < 7; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var firstDay = (int)System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        var names = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.AbbreviatedDayNames;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var c = 0; c < 7; c++)
        {
            var label = U.Eyebrow(names[(firstDay + c) % 7], size: 11).With(t => t.HorizontalAlignment = HorizontalAlignment.Center);
            Grid.SetColumn(label, c);
            grid.Children.Add(label);
        }
        var blanks = ((int)_month.DayOfWeek - firstDay + 7) % 7;
        var days = DateTime.DaysInMonth(_month.Year, _month.Month);
        var rows = (blanks + days + 6) / 7;
        for (var r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });
        for (var d = 1; d <= days; d++)
        {
            var date = new DateTime(_month.Year, _month.Month, d);
            var key = LearningCalendar.DateKey(date);
            var cell = DayCell(d, learned.Contains(key), frozen.Contains(key), scheduled.Contains(date), date == _selected, date == DateTime.Today);
            var button = new Button
            {
                Content = cell, Background = U.Solid(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0), Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, CornerRadius = new CornerRadius(10),
            };
            U.AutomationName(button, date.ToString("D"));
            button.Click += (_, _) => { _selected = date; Render(); };
            var index = blanks + d - 1;
            Grid.SetRow(button, 1 + index / 7);
            Grid.SetColumn(button, index % 7);
            grid.Children.Add(button);
        }

        var activity = S.Activities.FirstOrDefault(a => a.DateKey == LearningCalendar.DateKey(_selected));
        UIElement summary = activity is null
            ? U.Text("No recorded activity on this day.", 14, secondary: true)
            : U.H(24,
                U.H(6, U.Icon("", 14, U.SecondaryText), U.Text($"{(int)(activity.WatchedSeconds / 60)} minutes", 14, secondary: true)),
                U.H(6, U.Icon("", 14, U.SecondaryText), U.Text($"{activity.Sessions} sessions", 14, secondary: true)),
                U.H(6, U.Icon("", 14, U.SecondaryText), U.Text($"{activity.XpEarned} XP", 14, secondary: true)),
                U.H(6, U.Icon("", 14, U.SecondaryText), U.Text($"{activity.CompletedPodcastIDs.Count} completed", 14, secondary: true)));

        var list = U.V(10, new Border { Height = 1, Background = U.Solid(U.EdgeColor) }, U.Strong("Scheduled", 16));
        var onDay = S.Podcasts.Where(p => p.ScheduledAt is { } at && at.LocalDateTime.Date == _selected.Date).OrderBy(p => p.ScheduledAt).ToList();
        if (onDay.Count == 0) list.Children.Add(U.Text("Nothing scheduled for this day.", 14, secondary: true));
        foreach (var p in onDay)
            list.Children.Add(U.Row(
                U.H(10, U.Icon("", 16, U.TintColor), U.V(2, U.Text(p.Title, 14, true, wrap: false), U.Caption(p.ScheduledAt!.Value.LocalDateTime.ToString("t")))),
                U.Chunky("Open", () => W.OpenPlayer(p), Chunk.Secondary),
                U.Chunky("", () => S.Schedule(p, null), Chunk.Secondary, glyph: "").With(b => U.AutomationName(b, "Remove schedule"))));
        return U.Card(U.V(16, header, grid, summary, list), 20);
    }

    /// PlayCalendarDay: flame circle when learned, tilted ice tile when frozen, dashed ring for today, a gem dot when scheduled.
    private static UIElement DayCell(int day, bool learned, bool frozen, bool scheduled, bool selected, bool today)
    {
        var grid = new Grid { Width = 40, Height = 40 };
        if (learned) grid.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 34, Height = 34, Fill = U.Lift(Play.Flame) });
        else if (frozen) grid.Children.Add(new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(9), Background = U.Lift(Play.Ice), RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5), RenderTransform = new Microsoft.UI.Xaml.Media.RotateTransform { Angle = 8 } });
        else if (today) grid.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 34, Height = 34, Stroke = U.Solid(Play.Flame), StrokeThickness = 2, StrokeDashArray = { 2, 1.5 } });
        if (selected) grid.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 40, Height = 40, Stroke = U.Tint, StrokeThickness = 3 });
        grid.Children.Add(new TextBlock
        {
            Text = $"{day}", FontFamily = U.Display, FontSize = 13, FontWeight = learned || frozen ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = U.Solid(learned || frozen ? Microsoft.UI.Colors.White : U.PrimaryText), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        if (scheduled) grid.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 6, Height = 6, Fill = U.Solid(Play.Gem), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) });
        return grid;
    }

    // MARK: Goals

    private static UIElement Goals()
    {
        var day = S.Today();
        var goal = S.HabitSettings.CurrentDailyGoalMinutes;
        var weekly = new NumberBox { HorizontalAlignment = HorizontalAlignment.Left, Header = "Weekly goal (hours)", Value = S.Stats.WeeklyGoalHours, Minimum = 0.5, Maximum = 40, SmallChange = 0.5, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, Width = 180 };
        weekly.ValueChanged += (_, e) => { if (double.IsFinite(e.NewValue) && e.NewValue != S.Stats.WeeklyGoalHours) S.SetWeeklyGoal(e.NewValue); };
        var row = new Grid { ColumnSpacing = 16 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(GoalCard("Daily", S.HabitLoop.LearnedSeconds(day) / Math.Max(1, goal * 60), Play.Flame, $"{S.TodayWatchedMinutes} / {goal:0} min",
            U.Caption("Adapts: grows after two finished days in a row and holds when you miss.")));
        var weeklyCard = GoalCard("Weekly", S.Stats.WeeklyGoalProgress, Play.Gem, $"{S.Stats.WeeklySecondsWatched / 3600:0.0}h / {S.Stats.WeeklyGoalHours:0.#}h", weekly);
        Grid.SetColumn(weeklyCard, 1);
        row.Children.Add(weeklyCard);
        var stats = new Grid { ColumnSpacing = 16 };
        var items = new[] { ("Total time", S.Stats.FormattedTotalTime, ""), ("Completed", $"{S.Stats.PodcastsCompleted}", ""), ("Sessions", $"{S.Stats.SessionsCount}", ""), ("Notes", $"{S.Stats.TotalNotesTaken}", "") };
        for (var i = 0; i < items.Length; i++)
        {
            stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var (label, value, glyph) = items[i];
            var tile = U.Card(U.H(12, U.Badge(glyph, U.TintColor, 36, 11, 16), U.V(0, U.Strong(value, 20, wrap: false), U.Caption(label))), 14, 18, 3);
            Grid.SetColumn(tile, i);
            stats.Children.Add(tile);
        }
        return U.V(16, row, stats);
    }

    private static FrameworkElement GoalCard(string title, double value, Color tint, string label, UIElement? extra) =>
        U.Card(U.V(10, U.Eyebrow(title, size: 13), U.Bar(value, tint, 12), U.Strong(label, 15), extra), 18, 18);

    // MARK: Shop, recall, badges

    private static UIElement Shop()
    {
        var gems = S.HabitLoop.Gems;
        var wager = S.HabitLoop.ActiveWager(S.Today());
        var panel = U.V(12,
            U.Row(U.Strong("Rewards", 20), U.Pill(U.Gem(16), $"{gems}", Play.Gem)),
            U.Text($"{S.StreakStatus.Freezes}/2 freezes · {(int)(S.HabitLoop.BoostSeconds / 60)} boosted learning minutes left", 14, secondary: true),
            U.H(10,
                U.Chunky("Refill freeze · 100", () => _ = S.PurchaseHabitItem("freeze"), Chunk.Gem, glyph: "").With(b => b.IsEnabled = gems >= 100 && S.StreakStatus.Freezes < 2),
                U.Chunky("7-day promise · 20", () => _ = S.PurchaseHabitItem("wager"), Chunk.Flame, glyph: "").With(b => b.IsEnabled = gems >= 20 && wager is null)),
            U.Caption(wager is null
                ? "Seven actual learning days return 40 gems. A missed day loses the 20-gem stake; freezes do not satisfy the promise. Purchases require account sync."
                : $"Your seven-day promise started {wager.Day} and is running."));
        if (S.HabitMessage is { } message) panel.Children.Add(U.Info(message));
        var league = S.League;
        if (league.History.Count > 0)
        {
            panel.Children.Add(new Border { Height = 1, Background = U.Solid(U.EdgeColor) });
            foreach (var (week, minutes) in league.History.TakeLast(4))
                panel.Children.Add(U.Row(U.Caption($"Your week of {week}"), U.Caption($"{minutes:0} min")));
        }
        return U.Card(panel, 20);
    }

    private static UIElement Recall(string day)
    {
        var due = S.HabitLoop.Reviews.Select(r => (Review: r, Stage: r.DueStage(day))).Where(x => x.Stage is not null && x.Review.Questions.Count > 0).ToList();
        if (due.Count == 0) return new Border();
        var (review, stage) = due[0];
        var title = S.Podcasts.FirstOrDefault(p => p.Id == review.PodcastID)?.Title ?? "Episode";
        var panel = U.V(14,
            U.H(12, U.Badge("", Play.Success, 40, 12, 18), U.V(2, U.Strong(stage == 0 ? "First recall" : $"Day {stage} review", 20), U.Caption(title))),
            U.Caption("Spaced reviews on days 0, 1, 3 and 7 keep what you learned."));
        var choices = new List<RadioButtons>();
        foreach (var q in review.Questions.Take(3))
        {
            var radios = new RadioButtons { Header = q.Question, ItemsSource = q.Choices };
            choices.Add(radios);
            panel.Children.Add(radios);
        }
        panel.Children.Add(U.Chunky("Check answers", () =>
        {
            var correct = review.Questions.Take(3).Zip(choices).Count(x => x.Second.SelectedIndex == x.First.Answer);
            S.FinishRecall(review.Id, stage!.Value, correct);
        }, Chunk.Success, small: false));
        return U.Card(panel, 20);
    }

    private static FrameworkElement Badges()
    {
        var badges = S.HabitLoop.Badges;
        var panel = U.V(10, U.Strong("Your collection", 20));
        if (badges.Count == 0) panel.Children.Add(U.Text("Milestone badges appear at 3, 7, 14, 30, 50, 100 and 365 days.", 14, secondary: true));
        foreach (var b in badges.Take(10))
            panel.Children.Add(U.H(8, U.Icon("", 14, Play.GoldLip), U.Strong(b.Detail, 13, Play.GoldLip), U.Caption(b.Day)));
        return U.Card(panel, 20);
    }

    /// AchievementBadgeTile: gold medallion when earned, a grey lock otherwise.
    private static UIElement Achievements()
    {
        var unlocked = S.Achievements.Count(a => a.IsUnlocked);
        var panel = U.V(16, U.Row(U.Strong("Achievements", 22), U.Strong($"{unlocked} of {S.Achievements.Count}", 15, U.SecondaryText, wrap: false)));
        foreach (var category in Achievement.Categories)
        {
            var items = S.Achievements.Where(a => a.Category == category).ToList();
            if (items.Count == 0) continue;
            panel.Children.Add(U.Eyebrow(category));
            var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 170, ItemHeight = 178 };
            foreach (var a in items) grid.Children.Add(Medallion(a));
            panel.Children.Add(grid);
        }
        return panel;
    }

    private static UIElement Medallion(Achievement a)
    {
        var face = new Grid { Width = 62, Height = 66 };
        face.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 62, Height = 62, VerticalAlignment = VerticalAlignment.Bottom, Fill = U.Solid(a.IsUnlocked ? Play.GoldLip : Play.WithAlpha(U.SecondaryText, 0.25)) });
        face.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse
        {
            Width = 62, Height = 62, VerticalAlignment = VerticalAlignment.Top, Fill = a.IsUnlocked ? U.Lift(Play.Gold) : U.Solid(Play.WithAlpha(U.SecondaryText, 0.15)),
        });
        face.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 52, Height = 52, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 0, 0), Stroke = U.Solid(Color.FromArgb((byte)(a.IsUnlocked ? 140 : 50), 255, 255, 255)), StrokeThickness = 3 });
        face.Children.Add(U.Icon(a.IsUnlocked ? "" : "", 22, a.IsUnlocked ? Microsoft.UI.Colors.White : U.SecondaryText).With(i => { i.VerticalAlignment = VerticalAlignment.Top; i.Margin = new Thickness(0, 20, 0, 0); }));
        var tile = U.Card(U.V(8,
            face.With(f => f.HorizontalAlignment = HorizontalAlignment.Center),
            U.Strong(a.Title, 13, maxLines: 2).With(t => { t.TextAlignment = TextAlignment.Center; t.HorizontalAlignment = HorizontalAlignment.Center; }),
            U.Caption(a.Description).With(t => { t.TextAlignment = TextAlignment.Center; t.MaxLines = 3; t.TextTrimming = TextTrimming.CharacterEllipsis; })), 12, 18);
        tile.Margin = new Thickness(0, 0, 10, 10);
        tile.Opacity = a.IsUnlocked ? 1 : 0.75;
        U.AutomationName(tile, $"{a.Title}, {(a.IsUnlocked ? "unlocked" : "locked")}");
        return tile;
    }
}
