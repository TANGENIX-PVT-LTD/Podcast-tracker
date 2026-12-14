using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodTrackio.Core.Models;
using PodTrackio.Core.Services;

namespace PodTrackio.App.Ui;

/// <summary>Port of LibraryView.swift: search, categories, collections, downloads and episode actions.</summary>
public sealed class LibraryView : ViewBase
{
    private readonly TextBox _search = new() { PlaceholderText = "Search episodes and categories" };
    private readonly ComboBox _show = new() { ItemsSource = new[] { "All episodes", "In progress", "Not started", "Completed", "Downloaded", "Scheduled" }, SelectedIndex = 0, MinWidth = 150 };
    private readonly StackPanel _chips = new() { Spacing = 10 };
    private readonly StackPanel _list = new() { Spacing = 10 };
    private string? _categoryId, _listSignature;
    private Guid? _collectionId;

    public LibraryView()
    {
        _search.TextChanged += (_, _) => RebuildList();
        _show.SelectionChanged += (_, _) => RebuildList();
    }

    protected override UIElement Build()
    {
        RebuildList();
        var header = U.Row(
            U.V(4, U.Title("Library"), StorageLine()),
            U.Chunky("Add episode", () => _ = W.ShowAddEpisode(), Chunk.Primary, glyph: "\uE710"));
        var filters = new Grid { ColumnSpacing = 12 };
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 480 });
        _search.MinWidth = 220;
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_show, 1);
        filters.Children.Add(U.Detach(_search));
        filters.Children.Add(U.Detach(_show));
        return U.Page(U.V(18, header, filters, _chips, _list));
    }

    private static UIElement StorageLine()
    {
        var media = S.Media;
        var used = media.UsedBytes / 1_073_741_824.0;
        var tools = media.Tools.YtDlp is null ? " · Downloads unavailable: yt-dlp is missing." : "";
        return U.Caption($"{S.Podcasts.Count} episodes · downloads {used:0.0} of {DownloadSettings.StorageLimitBytes / 1_073_741_824} GB · {media.Settings.Quality.Title()}{tools}");
    }

    public override void Refresh()
    {
        if (ListSignature() != _listSignature) RebuildList();
    }

    private static string ListSignature() => string.Join("|", S.Podcasts.Count, S.Collections.Count, S.Categories.Count, U.Dark,
        string.Join(",", S.Podcasts.Select(p => $"{p.Id}{p.IsCompleted}{p.CategoryID}{(int)(p.ProgressPercentage * 100)}{p.ScheduledAt}{p.Title}{S.Media.State(p.YoutubeVideoId).Label}")));

    private IEnumerable<Podcast> Filtered()
    {
        IEnumerable<Podcast> items = S.Podcasts.OrderByDescending(p => p.DateAdded);
        var query = _search.Text.Trim();
        if (query.Length > 0)
            items = items.Where(p => p.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (S.Category(p.CategoryID)?.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false));
        if (_categoryId is { } category) items = items.Where(p => p.CategoryID == category);
        if (_collectionId is { } id && S.Collections.FirstOrDefault(c => c.Id == id) is { } collection)
            items = collection.VideoIDs.Select(v => S.Podcasts.FirstOrDefault(p => p.YoutubeVideoId == v)).OfType<Podcast>()
                .Where(p => items.Contains(p));
        return _show.SelectedIndex switch
        {
            1 => items.Where(p => p.HasProgress),
            2 => items.Where(p => !p.IsCompleted && p.TotalWatchedSeconds == 0),
            3 => items.Where(p => p.IsCompleted),
            4 => items.Where(p => S.Media.State(p.YoutubeVideoId).Phase == DownloadPhase.Downloaded),
            5 => items.Where(p => p.ScheduledAt is not null && !p.IsCompleted).OrderBy(p => p.ScheduledAt),
            _ => items,
        };
    }

    /// The Mac filter bar: category chips, then collection chips; the selected chip is a primary chunky button.
    private void RebuildChips()
    {
        _chips.Children.Clear();
        var categories = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        categories.Children.Add(Chip("All", null, _categoryId is null, () => _categoryId = null));
        foreach (var c in S.Categories)
            categories.Children.Add(Chip(c.Name, U.CategoryColor(c), _categoryId == c.Id, () => _categoryId = _categoryId == c.Id ? null : c.Id));
        _chips.Children.Add(new ScrollViewer { Content = categories, HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled, Padding = new Thickness(0, 0, 0, 12) });
        if (S.Collections.Count == 0) return;
        var collections = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        collections.Children.Add(U.H(6, U.Icon("\uE8F1", 13, U.SecondaryText), U.Caption("Collections")));
        collections.Children.Add(Chip("All collections", null, _collectionId is null, () => _collectionId = null));
        foreach (var c in S.Collections.OrderBy(c => c.SortOrder))
            collections.Children.Add(Chip(c.Title, null, _collectionId == c.Id, () => _collectionId = _collectionId == c.Id ? null : c.Id));
        _chips.Children.Add(new ScrollViewer { Content = collections, HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled, Padding = new Thickness(0, 0, 0, 12) });
    }

    private Button Chip(string title, Windows.UI.Color? color, bool selected, Action select)
    {
        var button = U.Chunky(title, () => { select(); RebuildList(); }, selected ? Chunk.Primary : Chunk.Secondary);
        if (color is { } c)
        {
            if (selected) { button.Background = U.Solid(c); button.BorderBrush = U.Solid(Play.Shade(c, 0.22)); }
            else button.Foreground = U.Solid(U.Dark ? Microsoft.UI.Colors.White : Play.Shade(c, 0.1));
        }
        return button;
    }

    private void RebuildList()
    {
        _listSignature = ListSignature();
        RebuildChips();
        _list.Children.Clear();
        var items = Filtered().ToList();
        if (S.Podcasts.Count == 0)
        {
            _list.Children.Add(U.Empty("\uE8F1", "Your library is empty", "Add a YouTube episode you genuinely want to learn from, or import a whole playlist.",
                U.Chunky("Add your first episode", () => _ = W.ShowAddEpisode(), Chunk.Primary, glyph: "\uE710")));
            return;
        }
        if (_collectionId is { } id && S.Collections.FirstOrDefault(c => c.Id == id) is { } selected)
            _list.Children.Add(U.Row(U.Caption($"Collection · {selected.VideoIDs.Count} episodes"),
                U.Chunky("Delete collection", async () =>
                {
                    if (XamlRoot is not null && await U.Confirm(XamlRoot, "Delete collection?", "Episodes stay in your library.", "Delete")) { S.DeleteCollection(selected); _collectionId = null; }
                }, Chunk.Secondary, glyph: "\uE74D")));
        if (items.Count == 0) { _list.Children.Add(U.Empty("\uE721", "No matching episodes", "Try a different search or category.")); return; }
        foreach (var p in items) _list.Children.Add(Row(p));
    }

    private UIElement Row(Podcast p)
    {
        var state = S.Media.State(p.YoutubeVideoId);
        var category = S.Category(p.CategoryID);
        var meta = U.H(14);
        meta.Children.Add(U.H(5, U.Icon("\uE8EC", 12, U.CategoryColor(category)), U.Text(category?.Name ?? "General", 12).With(t => t.Foreground = U.Solid(U.CategoryColor(category)))));
        if (p.IsCompleted) meta.Children.Add(U.H(5, U.Icon("\uE73E", 12, Play.Success), U.Text("Completed", 12).With(t => t.Foreground = U.Solid(Play.SuccessLip))));
        else if (p.HasProgress) meta.Children.Add(U.Caption($"{p.ProgressPercentage * 100:0}% watched"));
        if (p.ScheduledAt is { } at) meta.Children.Add(U.H(5, U.Icon("\uE787", 12, Play.Flame), U.Text(at.LocalDateTime.ToString("MMM d, HH:mm"), 12).With(t => t.Foreground = U.Solid(Play.FlameDeep))));
        if (state.Phase != DownloadPhase.NotDownloaded)
        {
            var (glyph, color) = state.Phase switch
            {
                DownloadPhase.Downloaded => ("\uE73E", Play.Success),
                DownloadPhase.Failed => ("\uE7BA", Play.Error),
                _ => ("\uE896", U.SecondaryText),
            };
            meta.Children.Add(U.H(5, U.Icon(glyph, 12, color), U.Caption(state.Label)));
        }
        var text = U.V(7, U.Strong(p.Title, 16, maxLines: 2), meta,
            p.HasProgress && !p.IsCompleted ? U.Bar(p.ProgressPercentage, U.TintColor, 8).With(b => b.MaxWidth = 360) : null);
        text.VerticalAlignment = VerticalAlignment.Center;

        var more = new MenuFlyout();
        void Item(string label, string glyph, Action action) { var item = new MenuFlyoutItem { Text = label, Icon = new FontIcon { Glyph = glyph } }; item.Click += (_, _) => action(); more.Items.Add(item); }
        Item("Open", "\uE768", () => W.OpenPlayer(p));
        if (!p.IsCompleted) Item("Mark as completed", "\uE73E", () => S.MarkCompleted(p));
        Item(p.ScheduledAt is null ? "Schedule…" : "Reschedule…", "\uE787", () => _ = Schedule(p));
        if (p.ScheduledAt is not null) Item("Clear schedule", "\uE711", () => S.Schedule(p, null));
        var categories = new MenuFlyoutSubItem { Text = "Category", Icon = new FontIcon { Glyph = "\uE8EC" } };
        foreach (var c in S.Categories)
        {
            var item = new ToggleMenuFlyoutItem { Text = c.Name, IsChecked = c.Id == p.CategoryID };
            item.Click += (_, _) => S.SetCategory(p, c.Id);
            categories.Items.Add(item);
        }
        more.Items.Add(categories);
        switch (state.Phase)
        {
            case DownloadPhase.NotDownloaded or DownloadPhase.Failed:
                Item("Download for offline", "\uE896", () => _ = Download(p));
                break;
            case DownloadPhase.Queued or DownloadPhase.Downloading:
                Item("Cancel download", "\uE711", () => S.Media.Cancel(p.YoutubeVideoId));
                break;
            case DownloadPhase.Downloaded:
                Item("Delete download", "\uE74D", () => S.Media.Delete(p.YoutubeVideoId));
                break;
        }
        more.Items.Add(new MenuFlyoutSeparator());
        Item("Remove from library", "\uE74D", async () =>
        {
            if (XamlRoot is not null && await U.Confirm(XamlRoot, "Remove episode?", $"“{p.Title}”, its notes and summary are removed from every device.", "Remove")) S.RemovePodcast(p);
        });

        var download = state.Phase switch
        {
            DownloadPhase.NotDownloaded or DownloadPhase.Failed => U.Chunky("", () => _ = Download(p), Chunk.Secondary, glyph: "\uE896"),
            DownloadPhase.Queued or DownloadPhase.Downloading => U.Chunky("", () => S.Media.Cancel(p.YoutubeVideoId), Chunk.Secondary, glyph: "\uE711"),
            _ => null,
        };
        if (download is not null) U.AutomationName(download, state.Phase is DownloadPhase.Queued or DownloadPhase.Downloading ? "Cancel download" : "Download");
        var moreButton = U.Chunky("", () => { }, Chunk.Secondary, glyph: "\uE712");
        moreButton.Flyout = more;
        U.AutomationName(moreButton, "More actions");
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(U.Thumbnail(p.ThumbnailURL, 132, 74, 10));
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        var actions = U.H(8, download, moreButton, U.Icon("\uE76C", 12, U.SecondaryText));
        actions.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(actions, 2); grid.Children.Add(actions);
        var tile = U.Tile(grid, () => W.OpenPlayer(p), radius: 18, padding: 12);
        U.AutomationName(tile, p.Title);
        return tile;
    }

    private async Task Download(Podcast p)
    {
        try { await S.Download(p); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (XamlRoot is not null && e is not OperationCanceledException) await U.Alert(XamlRoot, "Download failed", e.Message);
        }
    }

    private async Task Schedule(Podcast p)
    {
        if (XamlRoot is null) return;
        var start = (p.ScheduledAt ?? DateTimeOffset.Now.AddHours(1)).LocalDateTime;
        var date = new DatePicker { Date = new DateTimeOffset(start.Date) };
        var time = new TimePicker { Time = start.TimeOfDay, MinuteIncrement = 5 };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = U.Dark ? ElementTheme.Dark : ElementTheme.Light, Title = "Schedule episode", Content = U.V(12, date, time),
            PrimaryButtonText = "Schedule", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        S.Schedule(p, new DateTimeOffset(date.Date.Date + time.Time));
    }
}
