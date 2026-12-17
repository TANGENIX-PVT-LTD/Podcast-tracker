using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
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
    private readonly Grid _titleBar = new() { Height = 44 };
    private readonly Grid _body = new();
    private readonly Grid _detail = new();
    private readonly DispatcherQueueTimer _refresh;
    private NavigationView? _nav;
    private ContentControl? _badge, _footer;
    private ViewBase? _view;
    private string _section = "today";
    private string? _chromeSignature;
    private bool _dirty, _rendered;

    public event Action<Action>? Closing;

    private AppState State => _app.State;

    public MainWindow(App app)
    {
        _app = app;
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        BuildTitleBar();
        Grid.SetRow(_body, 1);
        _root.Children.Add(_titleBar);
        _root.Children.Add(_body);
        _window.Content = _root;
        _window.SystemBackdrop = new MicaBackdrop();
        _window.ExtendsContentIntoTitleBar = true;
        _window.SetTitleBar(_titleBar);
        _window.AppWindow.Resize(new SizeInt32(1320, 860));
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "PodTrackio.ico");
        if (File.Exists(icon)) _window.AppWindow.SetIcon(icon);
        _window.AppWindow.Closing += (_, e) => Closing?.Invoke(() => e.Cancel = true);

        _window.Activated += (_, e) => _active = e.WindowActivationState != WindowActivationState.Deactivated;
        State.WindowSignals = () =>
        {
            var minimized = _window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized };
            return (!_active || minimized || !_window.AppWindow.IsVisible, PodTrackio.App.Platform.InputIdle.Seconds() > 600);
        };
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

    private bool _active = true;

    public XamlRoot? XamlRoot => _root.XamlRoot;
    public bool IsFullScreen { get; private set; }
    internal ViewBase? CurrentView => _view;

    /// Video full screen: the window takes the whole display (FullScreen presenter) and the title bar
    /// and sidebar step aside so the player can fill it. The player view moves its surface itself.
    public void SetFullScreen(bool on)
    {
        if (IsFullScreen == on) return;
        IsFullScreen = on;
        try { _window.AppWindow.SetPresenter(on ? Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen : Microsoft.UI.Windowing.AppWindowPresenterKind.Overlapped); }
        catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(e); }
        _titleBar.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (_nav is not null) _nav.IsPaneVisible = !on;
    }
    public UIElement RootElement => _root;
    public string Section => _section;

    public void ShowAndActivate()
    {
        _window.AppWindow.Show();
        _window.Activate();
    }

    public void Hide() => _window.AppWindow.Hide();
    public void Close() => _window.Close();

    /// The Mica title bar: app icon and name, drawn in the window's own content.
    private void BuildTitleBar()
    {
        var logo = Path.Combine(AppContext.BaseDirectory, "Assets", "logo.png");
        var row = U.H(10,
            File.Exists(logo) ? new Image { Source = new BitmapImage(new Uri(logo)), Width = 18, Height = 18 } : null,
            new TextBlock { Text = "PodTrackio", FontSize = 12, FontFamily = U.Body, VerticalAlignment = VerticalAlignment.Center });
        row.Margin = new Thickness(16, 0, 0, 0);
        row.VerticalAlignment = VerticalAlignment.Center;
        _titleBar.Children.Add(row);
    }

    public void ApplyTheme()
    {
        var theme = AppTheme.Find(State.Preferences.Theme);
        U.Dark = theme.Appearance == ElementTheme.Dark
                 || (theme.Appearance == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Dark);
        U.TintColor = theme.Tint;
        _root.RequestedTheme = U.Dark ? ElementTheme.Dark : ElementTheme.Light;
        _root.Background = theme.Id != "system" ? theme.Backdrop
            // Screenshots cannot capture Mica, so preview renders paint its neutral tone instead.
            : Preview.Folder is not null ? new SolidColorBrush(U.Dark ? Windows.UI.Color.FromArgb(255, 0x20, 0x20, 0x20) : Windows.UI.Color.FromArgb(255, 0xF3, 0xF3, 0xF3))
            : new SolidColorBrush(Colors.Transparent);
        var bar = _window.AppWindow.TitleBar;
        bar.ButtonBackgroundColor = Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        bar.ButtonForegroundColor = U.Dark ? Colors.White : Colors.Black;
        bar.ButtonHoverBackgroundColor = U.Dark ? Windows.UI.Color.FromArgb(24, 255, 255, 255) : Windows.UI.Color.FromArgb(20, 0, 0, 0);
        if (_rendered) Render();
    }

    /// The detail backdrop: ThemeBackdrop's soft tinted glow in the top corner.
    private Grid Backdrop(UIElement content)
    {
        var theme = AppTheme.Find(State.Preferences.Theme);
        var grid = U.ClipToBounds(new Grid());
        var glow = new Microsoft.UI.Xaml.Shapes.Ellipse
        {
            Width = 620, Height = 620, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -300, -220, 0), IsHitTestVisible = false,
            Fill = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop { Color = Play.WithAlpha(theme.Tint, theme.Id == "system" ? 0.10 : 0.22), Offset = 0 },
                    new GradientStop { Color = Play.WithAlpha(theme.Tint, 0), Offset = 1 },
                },
            },
        };
        grid.Children.Add(glow);
        grid.Children.Add(content);
        return grid;
    }

    /// Rebuilds the shell: Login when signed out, otherwise the sidebar and current section.
    public void Render()
    {
        _rendered = true;
        // _detail is reused across renders: detach it from the previous NavigationView first,
        // otherwise a second render (sign-in fires several) throws "already the child of another element".
        if (_nav?.Content is Grid host) host.Children.Clear();
        if (_nav is not null) _nav.Content = null;
        _body.Children.Clear();
        _view?.Leave();
        _view = null;
        _chromeSignature = null;
        if (!State.Auth.IsAuthenticated)
        {
            _nav = null;
            Show(new LoginView());
            return;
        }
        _nav = new NavigationView
        {
            PaneDisplayMode = NavigationViewPaneDisplayMode.Left, IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsPaneToggleButtonVisible = false, IsSettingsVisible = true, OpenPaneLength = 264, IsTitleBarAutoPaddingEnabled = false,
        };
        foreach (var (tag, title, glyph) in Sections())
            _nav.MenuItems.Add(Item(tag, title, glyph));
        _badge = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        _footer = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        _nav.PaneHeader = new Border
        {
            Padding = new Thickness(14, 2, 14, 12),
            Child = U.V(12, _badge, U.Chunky("Add episode", () => _ = ShowAddEpisode(), Chunk.Primary, glyph: "\uE710", fullWidth: true)),
        };
        _nav.PaneFooter = new Border { Padding = new Thickness(12, 4, 12, 8), Child = _footer };
        _nav.Content = Backdrop(_detail);
        _nav.SelectionChanged += (_, e) =>
        {
            if (e.IsSettingsSelected) Navigate("settings", select: false);
            else if (e.SelectedItem is NavigationViewItem { Tag: string tag }) Navigate(tag, select: false);
        };
        _body.Children.Add(_nav);
        Navigate(_section);
        RefreshChrome();
    }

    private static NavigationViewItem Item(string tag, string title, string glyph) => new()
    {
        Content = new TextBlock { Text = title, FontFamily = U.Display, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 14 },
        Tag = tag, Icon = new FontIcon { Glyph = glyph },
    };

    private IEnumerable<(string Tag, string Title, string Glyph)> Sections()
    {
        yield return ("today", "Today", "\uE706");
        yield return ("library", "Library", "\uE8F1");
        yield return ("progress", "Progress", "\uE9D2");
        yield return ("brain", "Brain", "\uEA80");
        if (State.Manager is not null) yield return ("team", "Team", "\uE716");
    }

    /// The sidebar's live parts: StreakBadge on top, the active session card at the bottom.
    private void RefreshChrome()
    {
        if (_nav is null) return;
        if (State.Manager is not null && _nav.MenuItems.OfType<NavigationViewItem>().All(i => (string)i.Tag != "team"))
            _nav.MenuItems.Add(Item("team", "Team", "\uE716"));
        var streak = State.StreakStatus;
        var signature = string.Join("|", streak.Count, State.StreakProtectedToday, State.HabitLoop.Gems, State.Stats.TotalXP, State.SummaryStatus,
            State.SummaryInFlightFor, State.IsTracking, (int)State.CurrentSessionSeconds, State.SelectedPodcast?.Id, State.ActiveCommitment?.Id, State.SyncMessage);
        if (signature == _chromeSignature) return;
        _chromeSignature = signature;
        if (_badge is not null)
        {
            var lit = streak.Count > 0;
            _badge.Content = U.H(14,
                U.H(4, U.Flame(22, lit), U.Strong($"{streak.Count}", 16, lit ? Play.Flame : Play.Ash, wrap: false)),
                U.Pill(U.Gem(15), $"{State.HabitLoop.Gems}", Play.Gem),
                U.Pill(U.Icon("\uE945", 14, Play.GoldLip), $"{State.Stats.TotalXP}", Play.GoldLip));
            U.AutomationName((DependencyObject)_badge.Content, $"{streak.Count}-day streak, {State.HabitLoop.Gems} gems, {State.Stats.TotalXP} XP");
        }
        if (_footer is null) return;
        var footer = U.V(10);
        if (State.SummaryInFlightFor is not null && State.SummaryStatus.Length > 0)
            footer.Children.Add(U.H(8, U.Icon("\uE8EA", 13, U.SecondaryText), U.Caption(State.SummaryStatus)));
        if (State.IsTracking && State.SelectedPodcast is { } p)
        {
            var commitment = State.ActiveCommitment;
            footer.Children.Add(U.Card(U.V(6,
                U.Caption("Learning now"),
                U.Text(p.Title, 13, true).With(t => t.MaxLines = 2),
                U.Row(U.Strong(U.Clock(State.CurrentSessionSeconds), 15, wrap: false),
                    commitment is null ? U.H(4, U.Icon("\uE768", 11, U.SecondaryText), U.Caption("Playing")) : U.Caption($"{Math.Ceiling(commitment.RemainingSeconds / 60)} min left"))),
                padding: 12, radius: 16));
        }
        if (State.SyncMessage is { } sync) footer.Children.Add(U.Caption(sync));
        _footer.Content = footer;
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
        SetFullScreen(false);
        _view?.Leave();
        _view = view;
        view.Render();
        if (_nav is null) { _body.Children.Clear(); _body.Children.Add(view); }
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
            XamlRoot = XamlRoot, RequestedTheme = U.Dark ? ElementTheme.Dark : ElementTheme.Light, Title = "Add Episode", PrimaryButtonText = "Add", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary,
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
        Content = null;
        Content = Build();
    }

    public virtual void Refresh()
    {
        if (Signature() != _signature) Render();
    }

    public virtual void Leave() { }
}
