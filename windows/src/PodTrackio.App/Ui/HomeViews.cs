using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using PodTrackio.Core;
using PodTrackio.Core.Models;

namespace PodTrackio.App.Ui;

/// <summary>Port of LoginView.swift: email + password, or Google and Apple through Supabase OAuth in the system browser.</summary>
public sealed class LoginView : ViewBase
{
    // Kept across re-renders (the view rebuilds when sign-in state changes); the password is never stored.
    private static string _email = "";
    private static bool _passwordSignIn;

    protected override string Signature() => $"{S.Auth.IsSigningIn}|{S.Auth.AuthError}";

    protected override UIElement Build()
    {
        var auth = S.Auth;
        var panel = U.V(18,
            new Image { Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "logo.png"))), Width = 96, Height = 96, HorizontalAlignment = HorizontalAlignment.Left },
            U.Text("PodTrackio", 15, true, secondary: true),
            U.Text("Turn podcasts into\nknowledge you keep.", 34, true),
            U.Heading("Welcome"),
            U.Text("Sign in to continue to your learning workspace.", secondary: true));
        if (!App.Current.Config.IsConfigured)
        {
            panel.Children.Add(U.Info("This build has no Supabase configuration. Rebuild with podtrackio.config.json or set PODTRACKIO_SUPABASE_URL and PODTRACKIO_SUPABASE_ANON_KEY.", InfoBarSeverity.Error, "Not configured"));
            return Center(panel);
        }
        if (auth.IsSigningIn)
        {
            panel.Children.Add(U.H(12, new ProgressRing { IsActive = true, Width = 20, Height = 20 },
                U.Text(_passwordSignIn ? "Signing in…" : "Connecting securely… finish signing in in your browser.")));
            if (!_passwordSignIn) panel.Children.Add(U.Button("Cancel", auth.CancelSignIn));
        }
        else
        {
            var email = new TextBox { Header = "Email", PlaceholderText = "you@company.com", Text = _email, InputScope = new Microsoft.UI.Xaml.Input.InputScope { Names = { new Microsoft.UI.Xaml.Input.InputScopeName(Microsoft.UI.Xaml.Input.InputScopeNameValue.EmailSmtpAddress) } } };
            email.TextChanged += (_, _) => _email = email.Text;
            var password = new PasswordBox { Header = "Password", PlaceholderText = "Password" };
            void Submit()
            {
                _passwordSignIn = true;
                var pw = password.Password;
                _ = auth.SignInWithPassword(_email, pw).ContinueWith(_ => _passwordSignIn = false);
            }
            password.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) Submit(); };
            panel.Children.Add(email);
            panel.Children.Add(password);
            panel.Children.Add(U.Button("Sign in with email", Submit, primary: true));
            panel.Children.Add(U.Caption("or"));
            panel.Children.Add(U.Button("Continue with Google", () => { _passwordSignIn = false; App.Current.BeginSignIn("google"); }));
            panel.Children.Add(U.Button("Continue with Apple", () => { _passwordSignIn = false; App.Current.BeginSignIn("apple"); }));
        }
        if (auth.AuthError is { } error) panel.Children.Add(U.Info(error, InfoBarSeverity.Error));
        panel.Children.Add(U.Caption("Google and Apple open your browser to sign in, then return you here."));
        return Center(panel);
    }

    private static UIElement Center(UIElement content) => new Border
    {
        Child = U.Card(content, 36), MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };
}

/// <summary>Port of DashboardView.swift (TodayView), plus the member-side team assignments.</summary>
public sealed class TodayView : ViewBase
{
    protected override string Signature()
    {
        var next = S.NextPodcast;
        return string.Join("|", S.Today(), S.TodayWatchedMinutes, S.TodayRemainingMinutes, S.StreakStatus.Count, S.Stats.TotalXP, S.HabitLoop.Gems,
            next?.Id, (int)((next?.ProgressPercentage ?? 0) * 100), S.Assignments.Count, string.Join(",", S.Assignments.Select(a => a.Status)),
            S.ActiveCommitment?.Id, S.Activities.Count, S.Podcasts.Count, S.HabitMessage);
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
            U.Caption(DateTime.Now.ToString("dddd, MMMM d").ToUpperInvariant()),
            U.Title(Greeting()),
            U.Columns(left, right)));
    }

    private static string Greeting()
    {
        if (S.StreakProtectedToday) return "Streak protected. Keep the momentum.";
        var remaining = S.TodayRemainingMinutes;
        return remaining > 0 ? $"{remaining} minutes to protect your streak." : "Ready when you are.";
    }

    private static UIElement Assignments()
    {
        var who = S.Manager?.DisplayName is { Length: > 0 } name ? name : "your manager";
        var list = U.V(12, U.Heading($"Assigned by {who}"));
        foreach (var a in S.Assignments) list.Children.Add(AssignmentRow(a));
        return U.Card(list);
    }

    public static UIElement AssignmentRow(MemberAssignment a)
    {
        var podcast = S.Podcasts.FirstOrDefault(p => p.YoutubeVideoId == a.YoutubeVideoId);
        var status = a.Status switch { "in_progress" => "In progress", "completed" => "Completed", _ => "Assigned" };
        var row = U.V(6);
        if (a.Kind == "goal")
        {
            row.Children.Add(U.Text(a.Title.Length > 0 ? a.Title : "Learning goal", 15, true));
            var goal = new List<string>();
            if (a.DailyGoalMinutes is { } m) goal.Add($"{m:0} min a day");
            if (a.WeeklyGoalHours is { } h) goal.Add($"{h:0.#} h a week");
            row.Children.Add(U.Caption(string.Join(" · ", goal) + $" · {status}"));
        }
        else
        {
            var percent = TeamProgress.Percent(podcast);
            var target = a.TargetPercent ?? 100;
            row.Children.Add(U.Text(a.Title, 15, true));
            row.Children.Add(U.Caption($"{status} · {percent:0}% of {target}% watched" + (a.DueAt is { } due ? $" · due {due.LocalDateTime:MMM d}" : "")));
            row.Children.Add(U.Bar(target > 0 ? percent / target : 0));
            row.Children.Add(podcast is not null
                ? U.Button("Open", () => W.OpenPlayer(podcast), glyph: "")
                : U.Button("Add to library", () =>
                {
                    if (a.YoutubeVideoId is { } id) S.AddPodcast(a.Title, $"https://youtu.be/{id}", LearningCategory.GeneralID);
                }, glyph: ""));
        }
        if (a.Note.Length > 0) row.Children.Add(U.Text("“" + a.Note + "”", 13, secondary: true));
        return row;
    }

    private static UIElement HabitPanel()
    {
        var day = S.Today();
        var loop = S.HabitLoop;
        var goal = S.HabitSettings.CurrentDailyGoalMinutes;
        var learned = loop.LearnedSeconds(day);
        var streak = S.StreakStatus;
        var panel = U.V(12,
            U.Heading("Today's goal"),
            U.Text($"{(int)(learned / 60)} of {goal:0} minutes", 22, true),
            U.Bar(goal > 0 ? learned / (goal * 60) : 0),
            U.H(24, Stat("Streak", $"{streak.Count} days"), Stat("Freezes", $"{streak.Freezes}"), Stat("Quests", $"{loop.QuestCount(day)}/3"),
                Stat("Gems", $"{loop.Gems}"), Stat("Boost", U.Minutes(loop.BoostSeconds))));
        if (S.HabitMessage is { } message) panel.Children.Add(U.Info(message));
        return U.Card(panel);
    }

    public static UIElement Stat(string label, string value) => U.V(2, U.Caption(label), U.Text(value, 17, true));

    private static UIElement NextEpisode(Podcast next)
    {
        var text = U.V(8,
            U.Caption(next.HasProgress ? "CONTINUE WATCHING" : "UP NEXT"),
            U.Text(next.Title, 18, true),
            U.Caption(S.Category(next.CategoryID)?.Name ?? ""),
            U.Bar(next.ProgressPercentage),
            U.H(10, U.Button(next.HasProgress ? "Continue" : "Start learning", () => W.OpenPlayer(next), primary: true, glyph: ""),
                U.Button("Library", () => W.Navigate("library"))));
        var grid = new Grid { ColumnSpacing = 18 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(U.Rounded(U.Thumbnail(next.ThumbnailURL, 220, 124)));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return U.Card(grid);
    }

    private static UIElement EmptyQueue() => U.Card(U.V(14,
        U.Heading("Build your learning queue"),
        U.Button("Add your first episode", () => _ = W.ShowAddEpisode(), primary: true, glyph: "")));

    private static UIElement RescueCard()
    {
        if (S.ActiveCommitment is { } active)
        {
            var podcast = S.Podcasts.FirstOrDefault(p => p.Id == active.PodcastID);
            return U.Card(U.V(10,
                U.Heading("Focus promise in progress"),
                U.Text($"{Math.Ceiling(active.RemainingSeconds / 60)} of {active.TargetSeconds / 60:0} minutes left" + (podcast is null ? "" : $" · {podcast.Title}")),
                U.Bar(active.Progress),
                U.H(10, podcast is null ? null : U.Button("Keep going", () => W.OpenPlayer(podcast), primary: true),
                    U.Button("Cancel promise", S.CancelActiveCommitment))));
        }
        var minutes = new ComboBox { ItemsSource = new[] { "5 min", "10 min", "20 min" }, SelectedIndex = 1 };
        return U.Card(U.V(10,
            U.Heading("About to waste time?"),
            U.Text("Swap the scroll for a short, focused episode. The timer begins only when the video is actually playing. Pausing keeps your progress; it never fakes watch time.", secondary: true),
            U.H(10, minutes, U.Button("Start a rescue", () =>
            {
                if (S.NextPodcast is not { } next) { _ = W.ShowAddEpisode(); return; }
                S.PrepareCommitment(next, new[] { 5, 10, 20 }[Math.Max(0, minutes.SelectedIndex)], "scrolling");
                W.OpenPlayer(next);
            }, primary: true, glyph: ""))));
    }

    private static UIElement LevelCard()
    {
        var level = S.Stats.CurrentLevel;
        return U.Card(U.V(8,
            U.Caption("LEVEL"),
            U.Text($"{level.Number} · {level.Title}", 20, true),
            U.Bar(S.Stats.LevelProgress),
            U.Caption(level.XpToNext > 0 ? $"{S.Stats.XpForCurrentLevel} / {level.XpToNext} XP to the next level" : $"{S.Stats.TotalXP} XP · top level")));
    }

    private static UIElement LeagueCard()
    {
        var league = S.League;
        return U.Card(U.V(8,
            U.Caption("WEEKLY LEAGUE"),
            U.Text(league.Title, 20, true),
            U.Bar(league.TargetMinutes > 0 ? league.Minutes / league.TargetMinutes : 0),
            U.Caption($"{league.Minutes:0} of {league.TargetMinutes:0} minutes · {league.ActiveDays} active days")));
    }

    private static UIElement RecentActivity()
    {
        var list = U.V(10, U.Heading("Recent activity"));
        var days = S.Activities.OrderByDescending(a => a.DateKey, StringComparer.Ordinal).Take(7).ToList();
        if (days.Count == 0) list.Children.Add(U.Text("Your accurate daily history begins here.", secondary: true));
        foreach (var day in days)
        {
            var date = LearningCalendar.Date(day.DateKey);
            var minutes = (int)(Math.Max(day.WatchedSeconds, S.HabitLoop.LearnedSeconds(day.DateKey)) / 60);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(U.Text(date?.ToString("ddd, MMM d") ?? day.DateKey));
            var value = U.Caption($"{minutes} min · +{day.XpEarned} XP");
            Grid.SetColumn(value, 1);
            row.Children.Add(value);
            list.Children.Add(row);
        }
        return U.Card(list);
    }
}

/// <summary>Port of TeamView.swift, member side: what the manager assigned.</summary>
public sealed class TeamView : ViewBase
{
    protected override string Signature() => string.Join("|", S.Manager?.DisplayName, string.Join(",", S.Assignments.Select(a => a.Id + a.Status)), S.Podcasts.Count);

    protected override UIElement Build()
    {
        var name = S.Manager?.DisplayName is { Length: > 0 } n ? n : "your manager";
        var list = U.V(16, U.Title("Team"), U.Heading($"Assigned by {name}"));
        if (S.Assignments.Count == 0) list.Children.Add(U.Text("Nothing assigned yet.", secondary: true));
        foreach (var a in S.Assignments) list.Children.Add(U.Card(TodayView.AssignmentRow(a)));
        list.Children.Add(U.Caption("Summaries you request route to your team's Mac. Progress is reported as you watch."));
        list.Children.Add(U.Button("Refresh", () => _ = S.RefreshTeam(), glyph: ""));
        return U.Page(list);
    }
}

internal static class StateExtensions
{
    public static string Today(this AppState state) => LearningCalendar.DateKey(Clock.Now());
}
