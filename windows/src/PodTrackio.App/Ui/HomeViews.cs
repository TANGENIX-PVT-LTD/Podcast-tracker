using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using PodTrackio.Core;
using PodTrackio.Core.Models;
using Windows.UI;

namespace PodTrackio.App.Ui;

/// <summary>Port of LoginView.swift: brand panel beside a chunky sign-in card. Email + password, Google and Apple.</summary>
public sealed class LoginView : ViewBase
{
    // Kept across re-renders (the view rebuilds when sign-in state changes); the password is never stored.
    private static string _email = "";
    private static bool _passwordSignIn;

    protected override string Signature() => $"{S.Auth.IsSigningIn}|{S.Auth.AuthError}";

    protected override UIElement Build()
    {
        var layout = new Grid { ColumnSpacing = 72, MaxWidth = 1120, Padding = new Thickness(64, 24, 64, 48), VerticalAlignment = VerticalAlignment.Center };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(420) });
        var brand = BrandPanel();
        var card = SignInCard();
        Grid.SetColumn(card, 1);
        layout.Children.Add(brand);
        layout.Children.Add(card);

        var page = U.ClipToBounds(new Grid());
        page.Children.Add(Glow(U.TintColor, 560, HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, -260, -200, 0), 0.20));
        page.Children.Add(Glow(Color.FromArgb(255, 0x22, 0xC3, 0xE6), 520, HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(-160, 0, 0, -220), 0.16));
        page.Children.Add(new ScrollViewer { Content = layout, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        return page;
    }

    private static UIElement Glow(Color color, double size, HorizontalAlignment h, VerticalAlignment v, Thickness margin, double alpha) =>
        new Microsoft.UI.Xaml.Shapes.Ellipse
        {
            Width = size, Height = size, HorizontalAlignment = h, VerticalAlignment = v, Margin = margin, IsHitTestVisible = false,
            Fill = new RadialGradientBrush
            {
                GradientStops = { new GradientStop { Color = Play.WithAlpha(color, alpha), Offset = 0 }, new GradientStop { Color = Play.WithAlpha(color, 0), Offset = 1 } },
            },
        };

    private static UIElement BrandPanel()
    {
        var logo = Path.Combine(AppContext.BaseDirectory, "Assets", "logo.png");
        var panel = U.V(24,
            File.Exists(logo) ? new Image { Source = new BitmapImage(new Uri(logo)), Width = 112, Height = 112, HorizontalAlignment = HorizontalAlignment.Left } : null,
            U.V(12,
                U.Strong("PodTrackio", 48),
                U.Text("Turn podcasts into\nknowledge you keep.", 22, secondary: true)),
            U.V(14,
                Benefit("", "Keep every episode and note in one focused library"),
                Benefit("", "Pick up from the same moment on your Mac, iPhone and PC"),
                Benefit("", "Sync privately through your PodTrackio account")));
        panel.VerticalAlignment = VerticalAlignment.Center;
        return panel;
    }

    private static UIElement Benefit(string glyph, string text) =>
        U.Line(12, U.Icon(glyph, 16, U.TintColor).With(i => i.Width = 22), U.Text(text, 15, secondary: true));

    private static FrameworkElement SignInCard()
    {
        var auth = S.Auth;
        var panel = U.V(18,
            U.V(6, U.Strong("Welcome", 28), U.Text("Sign in to continue to your learning workspace.", 14, secondary: true)));
        if (!App.Current.Config.IsConfigured)
        {
            panel.Children.Add(Notice("This build has no Supabase configuration. Rebuild with podtrackio.config.json or set PODTRACKIO_SUPABASE_URL and PODTRACKIO_SUPABASE_ANON_KEY."));
            return U.Card(panel, 32, 28);
        }
        if (auth.IsSigningIn)
        {
            panel.Children.Add(U.H(10, new ProgressRing { IsActive = true, Width = 18, Height = 18 },
                U.Text(_passwordSignIn ? "Signing in…" : "Connecting securely… finish signing in in your browser.", 14, secondary: true)));
            if (!_passwordSignIn) panel.Children.Add(U.Chunky("Cancel", auth.CancelSignIn, Chunk.Secondary, fullWidth: true));
        }
        else
        {
            var email = new TextBox
            {
                Header = "Email", PlaceholderText = "you@company.com", Text = _email,
                InputScope = new Microsoft.UI.Xaml.Input.InputScope { Names = { new Microsoft.UI.Xaml.Input.InputScopeName(Microsoft.UI.Xaml.Input.InputScopeNameValue.EmailSmtpAddress) } },
            };
            email.TextChanged += (_, _) => _email = email.Text;
            var password = new PasswordBox { Header = "Password", PlaceholderText = "Password" };
            void Submit()
            {
                _passwordSignIn = true;
                var pw = password.Password;
                _ = auth.SignInWithPassword(_email, pw).ContinueWith(_ => _passwordSignIn = false);
            }
            password.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) Submit(); };
            panel.Children.Add(U.V(12, email, password));
            panel.Children.Add(U.Chunky("Sign in", Submit, Chunk.Primary, small: false, fullWidth: true));
            panel.Children.Add(Divider("or"));
            var apple = U.Chunky("Continue with Apple", () => { _passwordSignIn = false; App.Current.BeginSignIn("apple"); }, Chunk.Primary, fullWidth: true);
            apple.Background = U.Solid(Color.FromArgb(255, 0x11, 0x11, 0x11));
            apple.BorderBrush = U.Solid(Color.FromArgb(255, 0x00, 0x00, 0x00));
            if (U.Dark) { apple.Background = U.Solid(Microsoft.UI.Colors.White); apple.Foreground = U.Solid(Microsoft.UI.Colors.Black); apple.BorderBrush = U.Solid(Color.FromArgb(255, 0xC8, 0xC8, 0xC8)); }
            panel.Children.Add(U.V(10,
                apple,
                U.Chunky("Continue with Google", () => { _passwordSignIn = false; App.Current.BeginSignIn("google"); }, Chunk.Secondary, glyph: "", fullWidth: true)));
        }
        if (auth.AuthError is { } error) panel.Children.Add(Notice(error));
        panel.Children.Add(U.Line(8, U.Icon("", 12, U.SecondaryText), U.Caption("Signing out never deletes your library from this PC.")));
        return U.Card(panel, 32, 28);
    }

    private static UIElement Divider(string text)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Border Line() => new() { Height = 1, Background = U.Solid(U.EdgeColor), VerticalAlignment = VerticalAlignment.Center };
        var left = Line(); var right = Line();
        var label = U.Caption(text);
        Grid.SetColumn(label, 1); Grid.SetColumn(right, 2);
        grid.Children.Add(left); grid.Children.Add(label); grid.Children.Add(right);
        return grid;
    }

    /// The Mac's orange notice panel for sign-in errors.
    private static UIElement Notice(string message)
    {
        var orange = Color.FromArgb(255, 0xF5, 0x8A, 0x07);
        return new Border
        {
            Padding = new Thickness(14), CornerRadius = new CornerRadius(12),
            Background = U.Solid(Play.WithAlpha(orange, 0.10)), BorderBrush = U.Solid(Play.WithAlpha(orange, 0.28)), BorderThickness = new Thickness(1),
            Child = U.Line(10, U.Icon("", 16, orange), U.Text(message, 13)),
        };
    }
}

/// <summary>Port of DashboardView.swift (TodayView) with HabitLoopPanel, plus the member-side team assignments.</summary>
public sealed class TodayView : ViewBase
{
    private static readonly (string Id, string Title, string Glyph)[] Cues =
        [("scrolling", "Scrolling", ""), ("streaming", "OTT / Streaming", ""), ("anime", "Anime", ""), ("gaming", "Gaming", ""), ("other", "Something else", "")];

    protected override string Signature()
    {
        var next = S.NextPodcast;
        return string.Join("|", S.Today(), S.TodayWatchedMinutes, S.TodayRemainingMinutes, S.StreakStatus.Count, S.StreakStatus.Freezes, S.Stats.TotalXP, S.HabitLoop.Gems,
            next?.Id, (int)((next?.ProgressPercentage ?? 0) * 100), S.Assignments.Count, string.Join(",", S.Assignments.Select(a => a.Status)),
            S.ActiveCommitment?.Id, S.Activities.Count, S.Podcasts.Count, S.HabitMessage, S.HabitLoop.QuestCount(S.Today()), U.Dark, U.TintColor);
    }

    protected override UIElement Build()
    {
        var left = U.V(18);
        if (S.Assignments.Count > 0) left.Children.Add(Assignments());
        left.Children.Add(HabitPanel());
        left.Children.Add(S.NextPodcast is { } next ? NextEpisode(next) : EmptyQueue());
        left.Children.Add(RescueCard());
        var right = U.V(18, LevelCard(), LeagueCard(), RecentActivity());
        return U.Page(U.V(22,
            U.V(8, U.Eyebrow(DateTime.Now.ToString("dddd, MMMM d"), size: 13), U.Strong(Greeting(), 28)),
            U.Columns(left, right)));
    }

    private static string Greeting()
    {
        if (S.StreakProtectedToday) return "Streak safe. Keep the momentum going.";
        var remaining = S.TodayRemainingMinutes;
        if (S.StreakStatus.Count == 0) return remaining > 0 ? $"Light your streak with {remaining} minutes today." : "Ready when you are.";
        return remaining > 0 ? $"{remaining} minutes to keep your {S.StreakStatus.Count}-day streak." : "Ready when you are.";
    }

    // MARK: Team

    private static UIElement Assignments()
    {
        var who = S.Manager?.DisplayName is { Length: > 0 } name ? name : "your manager";
        var list = U.V(12, U.Line(10, U.Badge("", U.TintColor, 32, 10, 14), U.Strong($"Assigned by {who}", 18)));
        foreach (var a in S.Assignments) list.Children.Add(AssignmentRow(a));
        return U.Card(list);
    }

    public static UIElement AssignmentRow(MemberAssignment a)
    {
        var podcast = S.Podcasts.FirstOrDefault(p => p.YoutubeVideoId == a.YoutubeVideoId);
        var (status, color) = a.Status switch
        {
            "in_progress" => ("In progress", Play.Flame),
            "completed" => ("Completed", Play.Success),
            _ => ("Assigned", U.TintColor),
        };
        var chip = new Border
        {
            CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3, 8, 3), Background = U.Solid(Play.WithAlpha(color, U.Dark ? 0.25 : 0.14)),
            Child = U.Strong(status, 12, color, wrap: false),
        };
        var row = U.V(8);
        if (a.Kind == "goal")
        {
            var goal = new List<string>();
            if (a.DailyGoalMinutes is { } m) goal.Add($"{m:0} min a day");
            if (a.WeeklyGoalHours is { } h) goal.Add($"{h:0.#} h a week");
            row.Children.Add(U.Row(U.Line(10, U.Icon("", 16, U.TintColor), U.Strong(a.Title.Length > 0 ? a.Title : "Learning goal", 15)), chip));
            row.Children.Add(U.Caption(string.Join(" · ", goal)));
        }
        else
        {
            var percent = TeamProgress.Percent(podcast);
            var target = a.TargetPercent ?? 100;
            row.Children.Add(U.Row(U.Strong(a.Title, 15, maxLines: 2), chip));
            row.Children.Add(U.Bar(target > 0 ? percent / target : 0, a.Status == "completed" ? Play.Success : U.TintColor, 10));
            row.Children.Add(U.Row(
                U.Caption($"{percent:0}% of {target}% watched" + (a.DueAt is { } due ? $" · due {due.LocalDateTime:MMM d}" : "")),
                podcast is not null
                    ? U.Chunky("Open", () => W.OpenPlayer(podcast), Chunk.Secondary, glyph: "")
                    : U.Chunky("Add to library", () =>
                    {
                        if (a.YoutubeVideoId is { } id) S.AddPodcast(a.Title, $"https://youtu.be/{id}", LearningCategory.GeneralID);
                    }, Chunk.Secondary, glyph: "")));
        }
        if (a.Note.Length > 0) row.Children.Add(U.Text("“" + a.Note + "”", 13, secondary: true));
        return U.Card(row, 14, 16, 3);
    }

    // MARK: Habit loop (StreakHero + quests)

    private static UIElement HabitPanel()
    {
        var panel = U.V(12, StreakHero(), QuestTile());
        if (S.HabitMessage is { } message)
            panel.Children.Add(U.Card(U.Row(U.Text(message, 13), U.Chunky("", () => S.HabitMessage = null, Chunk.Secondary, glyph: "")), 12, 14, 2));
        return panel;
    }

    public static UIElement StreakHero()
    {
        var count = S.StreakStatus.Count;
        var freezes = S.StreakStatus.Freezes;
        var protectedToday = S.StreakProtectedToday;
        var risk = !protectedToday && count > 0 && DateTime.Now.Hour >= 18;
        var lit = count > 0;
        var status = protectedToday ? "Safe today" : risk ? $"Save it · {S.TodayRemainingMinutes} min" : count == 0 ? "Light it today" : $"{S.TodayRemainingMinutes} min to go";
        var statusColor = risk ? Play.Error : protectedToday ? Play.Success : U.SecondaryText;

        var freezeRow = U.H(4);
        for (var i = 0; i < 2; i++)
        {
            var on = i < freezes;
            freezeRow.Children.Add(new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(7),
                Background = U.Solid(on ? Play.WithAlpha(Play.Ice, 0.3) : Play.WithAlpha(U.SecondaryText, 0.10)),
                Child = U.Icon("", 13, on ? Play.IceDeep : Play.WithAlpha(U.SecondaryText, 0.4)),
            });
        }
        var top = U.Row(
            U.H(14, U.Flame(64, lit), U.V(0, U.Strong($"{count}", 42, lit ? Play.Flame : Play.Ash, wrap: false), U.Strong("day streak", 15, U.SecondaryText, wrap: false))),
            U.V(6, freezeRow.With(f => f.HorizontalAlignment = HorizontalAlignment.Right), U.Strong(status, 13, statusColor).With(t => t.TextAlignment = TextAlignment.Right)));
        var goal = S.HabitSettings.CurrentDailyGoalMinutes;
        var next = Milestones.First(m => m > count);
        var content = U.V(14, top, WeekStrip(),
            U.V(6,
                U.Bar(S.DailyGoalProgress(), protectedToday ? Play.Success : Play.Flame, 14),
                U.Row(U.Strong($"{S.TodayWatchedMinutes} / {goal:0} min today", 12, U.SecondaryText, wrap: false),
                    U.Strong($"{next - count} to {next}-day badge", 12, U.SecondaryText, wrap: false))));
        var tile = U.Tile(content, () => W.Navigate("progress"), selected: risk, tint: risk ? Play.Error : null, radius: 22, padding: 16);
        U.AutomationName(tile, $"{count}-day streak. {status}. Open progress.");
        return tile;
    }

    public static readonly int[] Milestones = [3, 7, 14, 30, 50, 100, 365, 1000, 10000];

    /// WeekStripView: this week's days as learned (flame), frozen (ice), today (dashed) or missed.
    public static UIElement WeekStrip()
    {
        var learned = S.HabitLoop.LearningDays(S.Activities);
        var frozen = S.StreakStatus.FrozenDays;
        var today = DateTime.Now.Date;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var grid = new Grid();
        for (var i = 0; i < 7; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var date = monday.AddDays(i);
            var key = LearningCalendar.DateKey(date);
            var isToday = date == today;
            var done = learned.Contains(key);
            UIElement cell;
            var empty = U.Dark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(255, 0xE5, 0xE5, 0xE5);
            if (done)
                cell = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = U.Lift(Play.Flame), BorderBrush = U.Solid(Play.WithAlpha(Play.FlameDeep, 0.35)), BorderThickness = new Thickness(2), Child = U.Icon("", 14, Microsoft.UI.Colors.White) };
            else if (frozen.Contains(key))
                cell = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(8), Background = U.Lift(Play.Ice), Child = U.Icon("", 14, Microsoft.UI.Colors.White), RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5), RenderTransform = new RotateTransform { Angle = 8 } };
            else if (isToday)
                cell = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 34, Height = 34, Stroke = U.Solid(Play.Flame), StrokeThickness = 3, StrokeDashArray = { 2.2, 1.8 } };
            else if (date < today)
                cell = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = U.Solid(empty), Child = U.Icon("", 10, Play.WithAlpha(U.SecondaryText, 0.6)) };
            else
                cell = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = U.Solid(empty) };
            var column = U.V(5, U.Strong(date.ToString("ddd")[..1], 13, isToday ? Play.Flame : U.SecondaryText, wrap: false).With(t => t.HorizontalAlignment = HorizontalAlignment.Center), cell);
            ((FrameworkElement)cell).HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(column, i);
            grid.Children.Add(column);
        }
        return grid;
    }

    private static readonly (string Title, string Glyph)[] Quests = [("Learn for five minutes", ""), ("Complete today’s goal", ""), ("Recall or capture a takeaway", "")];

    private static UIElement QuestTile()
    {
        var day = S.Today();
        var done = S.HabitLoop.QuestCount(day);
        var content = U.H(10,
            U.Icon(done == 3 ? "" : "", 20, done == 3 ? Play.Gold : Play.Flame),
            U.V(5,
                U.Strong(done == 3 ? "All quests done!" : $"{3 - done} quest{(3 - done == 1 ? "" : "s")} left today", 14, wrap: false),
                U.Bar(done / 3.0, Play.Gold, 9).With(b => b.Width = 130)),
            U.Icon("", 12, U.SecondaryText));
        var tile = U.Tile(content, () => { }, radius: 14, padding: 10);
        tile.HorizontalAlignment = HorizontalAlignment.Left;
        tile.Flyout = new Flyout { Content = QuestRows(day), Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        U.AutomationName(tile, $"{done} of 3 daily quests complete");
        return tile;
    }

    private static UIElement QuestRows(string day)
    {
        var seconds = S.HabitLoop.LearnedSeconds(day);
        var progress = new[] { Math.Min(1, seconds / 300), S.DailyGoalProgress(), S.HabitLoop.Has($"reflection/{day}") ? 1 : 0 };
        var list = U.V(12, U.Strong("Daily quests", 22));
        for (var i = 0; i < 3; i++)
        {
            var complete = S.HabitLoop.Has($"quest/{day}/{i + 1}/xp");
            list.Children.Add(U.Card(U.Row(
                U.Line(12, U.Badge(complete ? "" : Quests[i].Glyph, complete ? Play.Success : Play.Flame, 40, 12, 18),
                    U.V(6, U.Strong(Quests[i].Title, 15, wrap: false), U.Bar(complete ? 1 : progress[i], complete ? Play.Success : Play.Gold, 10).With(b => b.Width = 220))),
                U.Strong(complete ? "Done" : "+10 XP", 12, complete ? Play.Success : Play.GoldLip, wrap: false)), 12, 16, 3));
        }
        list.Children.Add(U.Line(10, U.Icon("", 20, Play.Gold),
            U.Strong(S.HabitLoop.Has($"chest/{day}") ? "Today’s chest is open" : "Finish all three to open today’s chest", 14, U.SecondaryText)));
        list.Children.Add(U.Caption("Three quests earn a chest: 5/10/20 gems (60/30/10%) and a 15-minute playback XP boost."));
        return new Border { Width = 400, Child = list };
    }

    // MARK: Next episode

    private static UIElement NextEpisode(Podcast next)
    {
        var thumb = U.Thumbnail(next.ThumbnailURL, 210, 118, 14);
        thumb.Children.Add(new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 3, 8, 3), Background = U.Tint,
            Child = U.Eyebrow(next.HasProgress ? "Continue" : "Up next", Microsoft.UI.Colors.White, 11),
        });
        var remaining = S.TodayRemainingMinutes;
        var risk = !S.StreakProtectedToday && S.StreakStatus.Count > 0 && DateTime.Now.Hour >= 18;
        var text = U.V(10,
            U.Strong(next.Title, 20, maxLines: 2),
            next.HasProgress ? U.Bar(next.ProgressPercentage, U.TintColor, 10) : null,
            U.Line(12,
                U.Chunky(next.HasProgress ? "Continue learning" : "Start learning", () =>
                {
                    if (S.TodayRemainingMinutes > 0) S.PrepareCommitment(next, S.TodayRemainingMinutes, "today");
                    W.OpenPlayer(next);
                }, risk ? Chunk.Flame : Chunk.Primary, glyph: ""),
                U.Strong(S.StreakProtectedToday ? "Daily goal complete" : $"{remaining} min to today’s goal", 13, U.SecondaryText)));
        text.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid { ColumnSpacing = 20 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(thumb);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return U.Card(grid, 16, 22);
    }

    private static UIElement EmptyQueue() => U.Card(U.V(14,
        U.Badge("", U.TintColor, 72, 24, 30).With(b => b.HorizontalAlignment = HorizontalAlignment.Center),
        U.Strong("Build your learning queue", 22).With(t => t.HorizontalAlignment = HorizontalAlignment.Center),
        U.Text("Add a YouTube episode you genuinely want to learn from.", 14, secondary: true).With(t => t.HorizontalAlignment = HorizontalAlignment.Center),
        U.Chunky("Add your first episode", () => _ = W.ShowAddEpisode(), Chunk.Primary, glyph: "").With(b => b.HorizontalAlignment = HorizontalAlignment.Center)), 24, 22);

    // MARK: Rescue

    private static UIElement RescueCard()
    {
        if (S.ActiveCommitment is { } active)
        {
            var podcast = S.Podcasts.FirstOrDefault(p => p.Id == active.PodcastID);
            return U.Card(U.V(12,
                U.Row(U.Line(16, U.Badge("", Play.Flame),
                    U.V(3, U.Strong("Focus promise in progress", 17), U.Text($"{Math.Ceiling(active.RemainingSeconds / 60)} of {active.TargetSeconds / 60:0} minutes left" + (podcast is null ? "" : $" · {podcast.Title}"), 13, secondary: true).With(t => t.MaxLines = 2)))),
                U.Bar(active.Progress, Play.Flame, 12),
                U.H(10, podcast is null ? null : U.Chunky("Keep going", () => W.OpenPlayer(podcast), Chunk.Flame, glyph: ""),
                    U.Chunky("Cancel promise", S.CancelActiveCommitment, Chunk.Secondary))));
        }
        return U.Card(U.Row(
            U.Line(16, U.Badge("", Play.Flame),
                U.V(3, U.Strong("About to waste time?", 17), U.Text("Name the impulse. Replace it with one small learning win.", 13, secondary: true))),
            U.Chunky("Rescue me", () => _ = ShowRescue(), Chunk.Flame, glyph: "").With(b => b.IsEnabled = S.NextPodcast is not null)));
    }

    /// DistractionRescueSheet: name the pull, pick the smallest promise, start playing.
    private static async Task ShowRescue()
    {
        if (W.XamlRoot is null || S.NextPodcast is not { } next) return;
        var cue = new RadioButtons { Header = "What is pulling you away?", SelectedIndex = 0 };
        foreach (var c in Cues) cue.Items.Add(c.Title);
        var minutes = new RadioButtons { Header = "Make the smallest promise you will keep", MaxColumns = 3, SelectedIndex = 0, ItemsSource = new[] { "5 min", "10 min", "20 min" } };
        var dialog = new ContentDialog
        {
            XamlRoot = W.XamlRoot, RequestedTheme = U.Dark ? ElementTheme.Dark : ElementTheme.Light, Title = "Distraction Rescue",
            PrimaryButtonText = "Replace it with focused minutes", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary,
            Content = U.V(18, cue, minutes,
                U.V(4, U.Eyebrow("Ready next"), U.Text(next.Title, 14, true), next.HasProgress ? U.Caption($"Resume from {U.Clock(next.LastPlaybackPosition)}") : null),
                U.Caption("The timer begins only when the video is actually playing. Pausing keeps your progress; it never fakes watch time.")),
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        S.PrepareCommitment(next, new[] { 5, 10, 20 }[Math.Max(0, minutes.SelectedIndex)], Cues[Math.Max(0, cue.SelectedIndex)].Id);
        W.OpenPlayer(next);
    }

    // MARK: Level, league, activity

    public static UIElement LevelCard()
    {
        var level = S.Stats.CurrentLevel;
        var nextTitle = Level.Levels[Math.Min(Level.Levels.Count - 1, level.Number)].Title;
        var toNext = Math.Max(0, level.MinXP + level.XpToNext - S.Stats.TotalXP);
        return U.Card(U.Row(
            U.Line(14,
                U.Ring(S.Stats.LevelProgress, Play.Gold, 62, 7, U.Icon("", 22, Play.Gold)),
                U.V(5, U.Eyebrow($"Level {level.Number}", Play.GoldLip), U.Strong(level.Title, 20, wrap: false),
                    U.Strong(level.XpToNext > 0 ? $"{toNext} XP to {nextTitle}" : "Top level reached", 13, U.SecondaryText, wrap: false))),
            U.V(2, U.Strong($"{S.Stats.TotalXP}", 22, Play.GoldLip, wrap: false).With(t => t.HorizontalAlignment = HorizontalAlignment.Right),
                U.Strong("total XP", 12, U.SecondaryText, wrap: false).With(t => t.HorizontalAlignment = HorizontalAlignment.Right))));
    }

    public static UIElement LeagueCard()
    {
        var league = S.League;
        var color = Play.TierColors[Math.Clamp(league.Tier, 0, 4)];
        var minutesLeft = Math.Max(0, (int)(league.TargetMinutes - league.Minutes));
        var daysLeft = Math.Max(0, 5 - league.ActiveDays);
        var line = (minutesLeft, daysLeft) switch
        {
            (0, 0) => "Promotion locked in!",
            (0, _) => $"Minutes done · {daysLeft} more active day{(daysLeft == 1 ? "" : "s")}",
            (_, 0) => $"{minutesLeft} min to promote",
            _ => $"{minutesLeft} min · {daysLeft} day{(daysLeft == 1 ? "" : "s")} to promote",
        };
        var days = new Grid { ColumnSpacing = 6 };
        for (var i = 0; i < 5; i++)
        {
            days.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var pip = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = i < league.ActiveDays ? U.Lift(color) : U.Solid(Play.WithAlpha(U.SecondaryText, 0.15)) };
            Grid.SetColumn(pip, i);
            days.Children.Add(pip);
        }
        return U.Card(U.V(12,
            U.Line(14, U.Shield(54, color, ""),
                U.V(3, U.Eyebrow($"{league.Title} league", color, 13), U.Strong(line, 17), U.Caption("You vs. your last 4 weeks. Resets Monday."))),
            U.Bar(league.TargetMinutes > 0 ? league.Minutes / league.TargetMinutes : 0, color, 12),
            days));
    }

    private static UIElement RecentActivity()
    {
        var list = U.V(10, U.Strong("Recent activity", 20));
        var learned = S.HabitLoop.LearningDays(S.Activities);
        var days = S.Activities.OrderByDescending(a => a.DateKey, StringComparer.Ordinal).Take(5).ToList();
        if (days.Count == 0) list.Children.Add(U.Text("Your accurate daily history begins here.", secondary: true));
        foreach (var day in days)
        {
            var done = learned.Contains(day.DateKey);
            var date = LearningCalendar.Date(day.DateKey);
            var minutes = (int)(Math.Max(day.WatchedSeconds, S.HabitLoop.LearnedSeconds(day.DateKey)) / 60);
            var dot = new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = done ? U.Lift(Play.Flame) : U.Solid(Play.Ash),
                Child = U.Icon(done ? "\uE73E" : "\uE708", 12, Microsoft.UI.Colors.White),
            };
            list.Children.Add(U.Row(U.H(10, dot, U.Strong(date?.ToString("MMM d, yyyy") ?? day.DateKey, 14, wrap: false)),
                U.Text($"{minutes} min", 13, secondary: true), U.Strong($"+{day.XpEarned} XP", 13, Play.GoldLip, wrap: false)));
        }
        return U.Card(list);
    }
}

/// <summary>Port of TeamView.swift, member side: what the manager assigned.</summary>
public sealed class TeamView : ViewBase
{
    protected override string Signature() => string.Join("|", S.Manager?.DisplayName, string.Join(",", S.Assignments.Select(a => a.Id + a.Status)), S.Podcasts.Count, U.Dark);

    protected override UIElement Build()
    {
        var name = S.Manager?.DisplayName is { Length: > 0 } n ? n : "your manager";
        var list = U.V(18,
            U.Row(U.V(5, U.Title("Team"), U.Text($"Assigned by {name}", 15, secondary: true)),
                U.Chunky("Refresh", () => _ = S.RefreshTeam(), Chunk.Secondary, glyph: "")));
        if (S.Assignments.Count == 0) list.Children.Add(U.Empty("", "Nothing assigned yet", "When your manager assigns an episode or a goal, it appears here."));
        foreach (var a in S.Assignments) list.Children.Add(TodayView.AssignmentRow(a));
        list.Children.Add(U.Caption("Summaries you request route to your team's Mac. Progress is reported as you watch."));
        return U.Page(list, 920);
    }
}

internal static class StateExtensions
{
    public static string Today(this AppState state) => LearningCalendar.DateKey(Clock.Now());

    /// dailyGoalProgress: learned seconds today over the (adaptive) goal.
    public static double DailyGoalProgress(this AppState state)
    {
        var day = state.Today();
        var goal = state.HabitLoop.GoalSeconds(day, state.HabitSettings.CurrentDailyGoalMinutes * 60);
        return Math.Min(1, state.HabitLoop.LearnedSeconds(day) / Math.Max(60, goal));
    }
}
