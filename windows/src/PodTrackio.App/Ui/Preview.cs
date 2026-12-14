using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using PodTrackio.Core;
using PodTrackio.Core.Models;
using PodTrackio.Core.Services;
using Windows.Graphics.Imaging;

namespace PodTrackio.App.Ui;

/// <summary>
/// Screenshot mode for CI (PODTRACKIO_PREVIEW=&lt;folder&gt;): sample data in a throwaway store, an offline
/// placeholder session, then each screen rendered to PNG. Nothing touches the real account or %LOCALAPPDATA%.
/// </summary>
internal static class Preview
{
    public static string? Folder => Environment.GetEnvironmentVariable("PODTRACKIO_PREVIEW") is { Length: > 0 } f ? f : null;

    /// An address that can never resolve, so any accidental request fails without leaving the machine.
    public static AppConfig Config() => new() { SupabaseUrl = "https://preview.invalid", SupabaseAnonKey = new string('x', 40) };

    public static LocalStore Store()
    {
        var root = Path.Combine(Path.GetTempPath(), "PodTrackio-preview-" + Guid.NewGuid().ToString("N"));
        var store = new LocalStore(root);
        Seed(store);
        return store;
    }

    private static readonly (string Id, string Title, int Category, double Progress, bool Done)[] Episodes =
    [
        ("arj7oStGLkU", "Inside the mind of a master procrastinator", 0, 0.42, false),
        ("H14bBuluwB8", "Grit: the power of passion and perseverance", 1, 0.0, false),
        ("UF8uR6Z6KLc", "2005 Stanford commencement address", 2, 1.0, true),
        ("iG9CE55wbtY", "Do schools kill creativity?", 3, 0.18, false),
        ("8S0FDjFBj8o", "How great leaders inspire action", 1, 0.0, false),
    ];

    private static void Seed(LocalStore store)
    {
        var now = DateTimeOffset.Now;
        var categories = LearningCategory.Defaults();
        var podcasts = new List<Podcast>();
        for (var i = 0; i < Episodes.Length; i++)
        {
            var (id, title, category, progress, done) = Episodes[i];
            podcasts.Add(new Podcast
            {
                Title = title, Url = $"https://www.youtube.com/watch?v={id}", YoutubeVideoId = id,
                ThumbnailURL = $"https://i.ytimg.com/vi/{id}/hqdefault.jpg", DateAdded = now.AddDays(-10 + i),
                CategoryID = categories[Math.Min(category, categories.Count - 1)].Id, Duration = 1080,
                TotalWatchedSeconds = 1080 * progress, LastPlaybackPosition = 1080 * progress, IsCompleted = done,
                CompletedAt = done ? now.AddDays(-2) : null, LastWatchedDate = progress > 0 ? now.AddHours(-20 + i) : null,
                ScheduledAt = i == 1 ? now.Date.AddHours(19) : null,
                Notes = i == 0 ? "Instant gratification monkey vs. the rational decision maker. Deadlines summon the panic monster." : "",
            });
        }
        store.SavePodcasts(podcasts);
        store.SaveCategories(categories);
        var activities = new List<DailyLearningActivity>();
        foreach (var (back, minutes) in new[] { (1, 22), (2, 31), (3, 12), (4, 27), (5, 18), (8, 9) })
            activities.Add(new DailyLearningActivity
            {
                DateKey = LearningCalendar.DateKey(now.AddDays(-back)), WatchedSeconds = minutes * 60, Sessions = 1 + minutes / 15,
                GoalMinutes = 10, GoalCompleted = minutes >= 10, XpEarned = minutes * 2,
            });
        activities.Add(new DailyLearningActivity { DateKey = LearningCalendar.DateKey(now), WatchedSeconds = 240, Sessions = 1, GoalMinutes = 10, XpEarned = 8 });
        store.SaveActivities(activities);
        store.SaveStats(new UserStats
        {
            TotalSecondsWatched = 7.5 * 3600, WeeklySecondsWatched = 2.1 * 3600, WeeklyGoalHours = 4, LongestStreak = 9,
            PodcastsCompleted = 7, TotalNotesTaken = 12, SessionsCount = 31, TotalPodcastsAdded = 14, WeekStartDate = now.AddDays(-3), DayStartDate = now.Date,
        });
        store.SaveSummaries([new PodcastSummary
        {
            PodcastID = podcasts[0].Id, Model = "Apple Intelligence", GeneratedAt = now.AddDays(-1),
            Brief = "Procrastination is a fight between the instant gratification monkey and the rational decision maker. Deadlines wake the panic monster, but long-term goals with no deadline never do, so they need a system of their own.",
            KeyTopics =
            [
                new() { Title = "The instant gratification monkey", Explanation = "Lives in the moment and steers toward whatever is easy and fun right now.", TimestampSeconds = 214 },
                new() { Title = "The panic monster", Explanation = "Appears near a deadline and is the only thing the monkey fears.", TimestampSeconds = 402 },
            ],
            MajorTakeaways = [new() { Title = "Watch the no-deadline goals", Explanation = "Health, relationships and learning have no panic monster, so they quietly slip." }],
            ActionPlan =
            [
                new() { Title = "Give one goal a fake deadline", Detail = "Pick a date this week and tell someone about it.", IsCompleted = true },
                new() { Title = "Learn 10 minutes before opening social apps", Detail = "Replace the first scroll of the day with one short episode." },
            ],
        }]);
        store.SavePreferences(new WindowsPreferences { Theme = Environment.GetEnvironmentVariable("PODTRACKIO_PREVIEW_THEME") ?? "system" });
    }

    /// Renders the login screen, signs in the placeholder session and renders every section.
    public static async Task Run(App app)
    {
        var folder = Folder!;
        Directory.CreateDirectory(folder);
        var window = app.Window;
        await Capture(window, Path.Combine(folder, "01-login.png"));
        app.State.Auth.UsePreviewSession("alex@example.com", "Alex Rivera");
        var library = app.State.Podcasts;
        app.State.UsePreviewTeam(new ManagerInfo { ManagerId = Guid.NewGuid(), DisplayName = "Sam (Learning lead)" },
        [
            new MemberAssignment { Id = Guid.NewGuid(), Kind = "episode", PodcastId = library[1].Id, YoutubeVideoId = library[1].YoutubeVideoId, Title = library[1].Title, Note = "Watch before Thursday's team sync.", TargetPercent = 80, DueAt = DateTimeOffset.Now.AddDays(3), Status = "assigned" },
            new MemberAssignment { Id = Guid.NewGuid(), Kind = "goal", Title = "Ten minutes a day", Note = "Small and steady this month.", DailyGoalMinutes = 10, Status = "in_progress" },
        ]);
        window.Render();
        var shots = new (string File, Action Show)[]
        {
            ("02-today.png", () => window.Navigate("today")),
            ("03-library.png", () => window.Navigate("library")),
            ("04-progress.png", () => window.Navigate("progress")),
            ("05-brain.png", () => window.Navigate("brain")),
            ("06-team.png", () => window.Navigate("team")),
            ("07-settings.png", () => window.Navigate("settings")),
            ("08-player.png", () => window.OpenPlayer(app.State.Podcasts[0])),
        };
        foreach (var (file, show) in shots)
        {
            show();
            await Capture(window, Path.Combine(folder, file));
        }
        // Full screen in and out (window presenter, sidebar and title bar hidden, surface moved).
        if (window.CurrentView is PlayerView player)
        {
            player.SetFullScreen(true);
            await Capture(window, Path.Combine(folder, "08b-player-fullscreen.png"));
            player.SetFullScreen(false);
            await Capture(window, Path.Combine(folder, "08c-player-restored.png"));
        }
        window.ClosePlayer();
        window.Navigate("today");
        await Capture(window, Path.Combine(folder, "09-today-1024.png"), 1024, 768);
        window.Navigate("library");
        await Capture(window, Path.Combine(folder, "10-library-1024.png"), 1024, 768);
        foreach (var theme in new[] { "midnight", "sunset" })
        {
            app.ApplyTheme(theme);
            window.Navigate("today");
            await Capture(window, Path.Combine(folder, $"11-today-{theme}.png"));
        }
        File.WriteAllText(Path.Combine(folder, "done.txt"), "ok");
    }

    /// CI screens are small (1024x768), so the content is laid out at a fixed size and clipped to it,
    /// rather than relying on the window's size.
    private static async Task Capture(MainWindow window, string path, double width = 1280, double height = 800)
    {
        var root = (FrameworkElement)window.RootElement;
        root.Width = width; root.Height = height;
        root.HorizontalAlignment = HorizontalAlignment.Left; root.VerticalAlignment = VerticalAlignment.Top;
        root.Clip = new Microsoft.UI.Xaml.Media.RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, width, height) };
        // Let layout settle and thumbnails load before rendering.
        await Task.Delay(TimeSpan.FromSeconds(3));
        var target = new RenderTargetBitmap();
        await target.RenderAsync(root);
        var pixels = (await target.GetPixelsAsync()).ToArray();
        using var file = File.Create(path);
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, file.AsRandomAccessStream());
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)target.PixelWidth, (uint)target.PixelHeight, 96, 96, pixels);
        await encoder.FlushAsync();
    }
}
