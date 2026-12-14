using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PodTrackio.App.Ui;
using PodTrackio.Core;
using PodTrackio.Core.Models;
using Windows.Graphics;

namespace PodTrackio.App;

/// <summary>Port of MainView.swift: login gate, sidebar sections, and the player replacing the detail pane.</summary>
public sealed class MainWindow
{
    private readonly App _app;
    private readonly Window _window = new() { Title = "PodTrackio" };
    private readonly Grid _root = new();
    private readonly Grid _detail = new();
    private readonly DispatcherQueueTimer _refresh;
    private NavigationView? _nav;
    private TextBlock? _streak, _session;
    private ViewBase? _view;
    private string _section = "today";
    private bool _dirty, _rendered;

    public event Action<Action>? Closing;

    private AppState State => _app.State;

    public MainWindow(App app)
    {
        _app = app;
        _window.Content = _root;
        _window.SystemBackdrop = new MicaBackdrop();
        _window.AppWindow.Resize(new SizeInt32(1320, 860));
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "PodTrackio.ico");
        if (File.Exists(icon)) _window.AppWindow.SetIcon(icon);
        _window.AppWindow.Closing += (_, e) => Closing?.Invoke(() => e.Cancel = true);

        State.Changed += () => _dirty = true;
        State.Media.Changed += () => _app.Run(() => _dirty = true);
        _app.Brain.Changed += () => _dirty = true;
        _refresh = app.Dispatcher.CreateTimer();
        _refresh.Interval = TimeSpan.FromMilliseconds(400);
        _refresh.Tick += (_, _) =>
        {
            if (!_dirty) return;
            _dirty = false;
            RefreshChrome();
            _view?.Refresh();
        };
        _refresh.Start();
        ApplyTheme();
        Render();
    }

    public XamlRoot? XamlRoot => _root.XamlRoot;

    public void ShowAndActivate()
    {
        _window.AppWindow.Show();
        _window.Activate();
    }

    public void Hide() => _window.AppWindow.Hide();
    public void Close() => _window.Close();

    public void ApplyTheme()
    {
        var theme = AppTheme.Find(State.Preferences.Theme);
        _root.RequestedTheme = theme.Appearance;
        _root.Background = theme.Backdrop ?? new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        U.Tint = new SolidColorBrush(theme.Tint);
        if (_rendered) Render();
    }

    /// Rebuilds the shell: Login when signed out, otherwise the sidebar and current section.
    public void Render()
    {
        _rendered = true;
        // _detail is reused across renders: detach it from the previous NavigationView first,
        // otherwise a second render (sign-in fires several) throws "already the child of another element".
        if (_nav is not null) _nav.Content = null;
        _root.Children.Clear();
        _view?.Leave();
        _view = null;
        if (!State.Auth.IsAuthenticated)
        {
            _nav = null;
            Show(new LoginView());
            return;
        }
        _nav = new NavigationView
        {
            PaneDisplayMode = NavigationViewPaneDisplayMode.Left, IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsSettingsVisible = true, OpenPaneLength = 240, PaneTitle = "PodTrackio",
        };
        foreach (var (tag, title, glyph) in Sections())
            _nav.MenuItems.Add(new NavigationViewItem { Content = title, Tag = tag, Icon = new FontIcon { Glyph = glyph } });
        _streak = U.Text("", 13, true);
        _session = U.Caption("");
        _nav.PaneHeader = new Border { Padding = new Thickness(16, 4, 16, 8), Child = _streak };
        _nav.PaneFooter = new Border { Padding = new Thickness(16, 8, 16, 12), Child = _session };
        _nav.Content = _detail;
        _nav.SelectionChanged += (_, e) =>
        {
            if (e.IsSettingsSelected) Navigate("settings", select: false);
            else if (e.SelectedItem is NavigationViewItem { Tag: string tag }) Navigate(tag, select: false);
        };
        _root.Children.Add(_nav);
        Navigate(_section);
        RefreshChrome();
    }

    private IEnumerable<(string Tag, string Title, string Glyph)> Sections()
    {
        yield return ("today", "Today", "");
        yield return ("library", "Library", "");
        yield return ("progress", "Progress", "");
        yield return ("brain", "Brain", "");
        if (State.Manager is not null) yield return ("team", "Team", "");
    }

    private void RefreshChrome()
    {
        if (_nav is null) return;
        if (State.Manager is not null && _nav.MenuItems.OfType<NavigationViewItem>().All(i => (string)i.Tag != "team"))
            _nav.MenuItems.Add(new NavigationViewItem { Content = "Team", Tag = "team", Icon = new FontIcon { Glyph = "" } });
        var streak = State.StreakStatus;
        if (_streak is not null) _streak.Text = $"🔥 {streak.Count}-day streak · ❄ {streak.Freezes}";
        if (_session is not null)
        {
            var parts = new List<string>();
            if (State.SummaryInFlightFor is not null && State.SummaryStatus.Length > 0) parts.Add(State.SummaryStatus);
            if (State.IsTracking && State.SelectedPodcast is { } p)
            {
                var commitment = State.ActiveCommitment;
                parts.Add($"Learning now · {U.Clock(State.CurrentSessionSeconds)}" + (commitment is null ? "" : $" · {Math.Ceiling(commitment.RemainingSeconds / 60)} min left") + $"\n{p.Title}");
            }
            if (State.SyncMessage is { } sync) parts.Add(sync);
            _session.Text = string.Join("\n\n", parts);
        }
    }

    public void Navigate(string section, bool select = true)
    {
        if (!State.Auth.IsAuthenticated) return;
        _section = section;
        if (State.SelectedPodcast is not null) State.Select(null);
        if (select && _nav is not null)
        {
            if (section == "settings") _nav.SelectedItem = _nav.SettingsItem;
            else _nav.SelectedItem = _nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == section);
        }
        Show(section switch
        {
            "library" => new LibraryView(),
            "progress" => new ProgressView(),
            "brain" => new BrainView(),
            "team" => new TeamView(),
            "settings" => new SettingsView(),
            _ => new TodayView(),
        });
    }

    public void OpenPlayer(Podcast podcast)
    {
        if (!State.Auth.IsAuthenticated) return;
        State.Select(podcast);
        Show(new PlayerView(podcast));
    }

    public void ClosePlayer()
    {
        State.Select(null);
        Navigate(_section);
    }

    private void Show(ViewBase view)
    {
        _view?.Leave();
        _view = view;
        view.Render();
        if (_nav is null) { _root.Children.Clear(); _root.Children.Add(view); }
        else { _detail.Children.Clear(); _detail.Children.Add(view); }
    }

    /// The add-episode dialog, shared by Today, Library and the toolbar shortcut.
    public async Task ShowAddEpisode()
    {
        if (XamlRoot is null) return;
        var url = new TextBox { PlaceholderText = "https://youtu.be/… or a playlist link", Header = "YouTube link" };
        var title = new TextBox { PlaceholderText = "Fetched automatically when left empty", Header = "Title (optional)" };
        var category = new ComboBox { Header = "Category", ItemsSource = State.Categories.Select(c => c.Name).ToList(), SelectedIndex = 0, MinWidth = 240 };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Add Episode", PrimaryButtonText = "Add", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary,
            Content = U.V(12, url, title, category, U.Caption("Playlist links import every available episode into a collection.")),
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var categoryId = State.Categories.ElementAtOrDefault(category.SelectedIndex)?.Id ?? LearningCategory.GeneralID;
        var link = url.Text.Trim();
        if (Core.Services.PlaylistImporter.PlaylistId(link) is not null && Podcast.ExtractVideoId(link) is null)
        {
            await ImportPlaylist(link, categoryId);
            return;
        }
        if (Podcast.ExtractVideoId(link) is not { } videoId) { await U.Alert(XamlRoot, "Not a YouTube link", "Paste a YouTube video or playlist link."); return; }
        var name = title.Text.Trim();
        if (name.Length == 0) name = await Core.Services.YouTubeMetadata.Title(videoId) ?? "";
        if (!State.AddPodcast(name, link, categoryId)) await U.Alert(XamlRoot, "Already in your library", "This episode is already in your library.");
    }

    private async Task ImportPlaylist(string link, string categoryId)
    {
        if (XamlRoot is null) return;
        var progress = new ContentDialog { XamlRoot = XamlRoot, Title = "Reading playlist…", Content = new ProgressRing { IsActive = true } };
        _ = progress.ShowAsync();
        try
        {
            var preview = await State.Playlists.Preview(link, CancellationToken.None);
            progress.Hide();
            var result = State.ImportPlaylist(preview, categoryId);
            await U.Alert(XamlRoot, "Playlist imported", $"{result.Added} added, {result.Reused} already in your library" + (result.Skipped > 0 ? $", {result.Skipped} unavailable." : "."));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            progress.Hide();
            await U.Alert(XamlRoot, "Playlist import failed", e.Message);
        }
    }
}

/// <summary>A section's content. Views rebuild only when their signature changes.</summary>
public abstract class ViewBase : UserControl
{
    private string? _signature;
    protected static AppState S => App.Current.State;
    protected static MainWindow W => App.Current.Window;

    protected virtual string Signature() => "";
    protected abstract UIElement Build();

    public void Render()
    {
        _signature = Signature();
        Content = Build();
    }

    public virtual void Refresh()
    {
        if (Signature() != _signature) Render();
    }

    public virtual void Leave() { }
}
