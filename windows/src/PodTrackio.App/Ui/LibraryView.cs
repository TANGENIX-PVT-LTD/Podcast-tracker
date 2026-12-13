using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodTrackio.Core.Models;
using PodTrackio.Core.Services;

namespace PodTrackio.App.Ui;

/// <summary>Port of LibraryView.swift: search, categories, collections, downloads and episode actions.</summary>
public sealed class LibraryView : ViewBase
{
    private readonly TextBox _search = new() { PlaceholderText = "Search episodes and categories", Width = 320 };
    private readonly ComboBox _category = new() { MinWidth = 180 };
    private readonly ComboBox _collection = new() { MinWidth = 200 };
    private readonly ComboBox _show = new() { ItemsSource = new[] { "All", "In progress", "Not started", "Completed", "Downloaded", "Scheduled" }, SelectedIndex = 0 };
    private readonly StackPanel _list = new() { Spacing = 10 };
    private string? _listSignature;

    public LibraryView()
    {
        _search.TextChanged += (_, _) => RebuildList();
        _category.SelectionChanged += (_, _) => RebuildList();
        _collection.SelectionChanged += (_, _) => RebuildList();
        _show.SelectionChanged += (_, _) => RebuildList();
    }

    protected override UIElement Build()
    {
        _category.ItemsSource = new[] { "All categories" }.Concat(S.Categories.Select(c => c.Name)).ToList();
        _category.SelectedIndex = 0;
        _collection.ItemsSource = new[] { "All collections" }.Concat(S.Collections.Select(c => c.Title)).ToList();
        _collection.SelectedIndex = 0;
        RebuildList();
        var header = U.H(10,
            U.Button("Add Episode", () => _ = W.ShowAddEpisode(), primary: true, glyph: ""),
            _search, _category, _collection, _show);
        return U.Page(U.V(18, U.Title("Library"), header, StorageLine(), _list));
    }

    private static UIElement StorageLine()
    {
        var media = S.Media;
        var used = media.UsedBytes / 1_073_741_824.0;
        var tools = media.Tools.YtDlp is null ? " · Downloads unavailable: yt-dlp is missing." : "";
        return U.Caption($"Downloads: {used:0.0} of {DownloadSettings.StorageLimitBytes / 1_073_741_824} GB · {media.Settings.Quality.Title()}{tools}");
    }

    public override void Refresh()
    {
        if (ListSignature() != _listSignature) RebuildList();
    }

    private static string ListSignature() => string.Join("|", S.Podcasts.Count, S.Collections.Count, S.Categories.Count,
        string.Join(",", S.Podcasts.Select(p => $"{p.Id}{p.IsCompleted}{p.CategoryID}{(int)(p.ProgressPercentage * 100)}{p.ScheduledAt}{p.Title}{S.Media.State(p.YoutubeVideoId).Label}")));

    private IEnumerable<Podcast> Filtered()
    {
        IEnumerable<Podcast> items = S.Podcasts.OrderByDescending(p => p.DateAdded);
        var query = _search.Text.Trim();
        if (query.Length > 0)
            items = items.Where(p => p.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (S.Category(p.CategoryID)?.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false));
        if (_category.SelectedIndex > 0 && S.Categories.ElementAtOrDefault(_category.SelectedIndex - 1) is { } category)
            items = items.Where(p => p.CategoryID == category.Id);
        if (_collection.SelectedIndex > 0 && S.Collections.ElementAtOrDefault(_collection.SelectedIndex - 1) is { } collection)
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

    private void RebuildList()
    {
        _listSignature = ListSignature();
        _list.Children.Clear();
        var items = Filtered().ToList();
        if (S.Podcasts.Count == 0) { _list.Children.Add(U.Text("Your library is empty. Add a YouTube episode or playlist to begin.", secondary: true)); return; }
        if (items.Count == 0) { _list.Children.Add(U.Text("No episodes match.", secondary: true)); return; }
        if (_collection.SelectedIndex > 0 && S.Collections.ElementAtOrDefault(_collection.SelectedIndex - 1) is { } selected)
            _list.Children.Add(U.H(10, U.Caption($"Collection · {selected.VideoIDs.Count} episodes"),
                U.Button("Delete collection", async () =>
                {
                    if (XamlRoot is not null && await U.Confirm(XamlRoot, "Delete collection?", "Episodes stay in your library.", "Delete")) S.DeleteCollection(selected);
                })));
        foreach (var p in items) _list.Children.Add(Row(p));
    }

    private UIElement Row(Podcast p)
    {
        var state = S.Media.State(p.YoutubeVideoId);
        var details = new List<string> { S.Category(p.CategoryID)?.Name ?? "General" };
        if (p.IsCompleted) details.Add("Completed");
        else if (p.HasProgress) details.Add($"{p.ProgressPercentage * 100:0}% watched");
        if (p.ScheduledAt is { } at) details.Add("Scheduled " + at.LocalDateTime.ToString("ddd MMM d, HH:mm"));
        if (state.Phase != DownloadPhase.NotDownloaded) details.Add(state.Label);
        var text = U.V(6, U.Text(p.Title, 15, true), U.Caption(string.Join(" · ", details)), U.Bar(p.IsCompleted ? 1 : p.ProgressPercentage));

        var more = new MenuFlyout();
        void Item(string label, Action action) { var item = new MenuFlyoutItem { Text = label }; item.Click += (_, _) => action(); more.Items.Add(item); }
        if (!p.IsCompleted) Item("Mark as completed", () => S.MarkCompleted(p));
        Item("Schedule…", () => _ = Schedule(p));
        if (p.ScheduledAt is not null) Item("Clear schedule", () => S.Schedule(p, null));
        var categories = new MenuFlyoutSubItem { Text = "Category" };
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
                Item("Download for offline", () => _ = Download(p));
                break;
            case DownloadPhase.Queued or DownloadPhase.Downloading:
                Item("Cancel download", () => S.Media.Cancel(p.YoutubeVideoId));
                break;
            case DownloadPhase.Downloaded:
                Item("Delete download", () => S.Media.Delete(p.YoutubeVideoId));
                break;
        }
        more.Items.Add(new MenuFlyoutSeparator());
        Item("Remove from library", async () =>
        {
            if (XamlRoot is not null && await U.Confirm(XamlRoot, "Remove episode?", $"“{p.Title}”, its notes and summary are removed from every device.", "Remove")) S.RemovePodcast(p);
        });

        var actions = U.H(8, U.Button(p.HasProgress ? "Continue" : "Play", () => W.OpenPlayer(p), primary: true, glyph: ""),
            new DropDownButton { Content = "More", Flyout = more });
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(U.Rounded(U.Thumbnail(p.ThumbnailURL, 144, 81), 8));
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        actions.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(actions, 2); grid.Children.Add(actions);
        return U.Card(grid, 12);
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
            XamlRoot = XamlRoot, Title = "Schedule episode", Content = U.V(12, date, time),
            PrimaryButtonText = "Schedule", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        S.Schedule(p, new DateTimeOffset(date.Date.Date + time.Time));
    }
}
