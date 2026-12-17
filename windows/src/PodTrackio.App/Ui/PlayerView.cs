using System.Text.Json;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using PodTrackio.Core.Models;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace PodTrackio.App.Ui;

/// <summary>
/// Port of PlayerView.swift. YouTube plays in WebView2 through the IFrame API, served from the same
/// https origin the Mac uses; a finished download plays in MediaPlayerElement. Watch time is credited
/// only from real playback (PlaybackCreditTracker in AppState).
/// </summary>
public sealed class PlayerView : ViewBase
{
    private const string Host = "com.tangenix.podtrackio";
    private readonly Podcast _podcast;
    private readonly DispatcherQueueTimer _notesTimer;
    private WebView2? _web;
    private MediaPlayerElement? _media;
    private Border? _player;
    private StackPanel? _left;
    private UIElement? _normal;
    private bool _fullScreen;
    private bool _useDownload;
    private bool _seeked;
    private readonly TextBlock _chip = U.Strong("", 13, Play.FlameDeep, wrap: false);
    private readonly ContentControl _summaryHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _chatList = new() { Spacing = 10 };
    private readonly ContentControl _banner = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _notes = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 320, PlaceholderText = "Write what you learned, quotes, and ideas to try." };
    private string? _summarySignature, _chatSignature, _bannerSignature;
    private string? _chatError;
    private bool _asking;

    public PlayerView(Podcast podcast)
    {
        _podcast = podcast;
        _useDownload = S.Media.PlayablePath(podcast.YoutubeVideoId) is not null;
        _notes.Text = podcast.Notes;
        _notesTimer = App.Current.Dispatcher.CreateTimer();
        _notesTimer.Interval = TimeSpan.FromSeconds(1.2);
        _notesTimer.IsRepeating = false;
        _notesTimer.Tick += (_, _) => SaveNotes();
        _notes.TextChanged += (_, _) => { _notesTimer.Stop(); _notesTimer.Start(); };
        _notes.LostFocus += (_, _) => SaveNotes();
    }

    private Podcast Current => S.Podcasts.FirstOrDefault(p => p.Id == _podcast.Id) ?? _podcast;

    private void SaveNotes()
    {
        _notesTimer.Stop();
        if (_notes.Text != Current.Notes) S.UpdateNotes(_podcast.Id, _notes.Text);
    }

    protected override UIElement Build()
    {
        var p = Current;
        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(U.Chunky("Back", W.ClosePlayer, Chunk.Secondary, glyph: ""));
        var title = U.Strong(p.Title, 22, wrap: false, maxLines: 1);
        title.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(title, 1); header.Children.Add(title);
        Grid.SetColumn(_chip, 2); _chip.VerticalAlignment = VerticalAlignment.Center; header.Children.Add(_chip);
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var fullScreen = U.Chunky("", () => SetFullScreen(true), Chunk.Secondary, glyph: "\uE740").With(b => { U.AutomationName(b, "Full screen"); } ).With(b => ToolTipService.SetToolTip(b, "Full screen (double-click the video; Esc to leave)"));
        Grid.SetColumn(fullScreen, 3); header.Children.Add(fullScreen);

        _fullScreen = false;
        var player = _player = new Border { CornerRadius = new CornerRadius(18), Height = 460, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black), Child = PlayerSurface() };
        var controls = U.H(10,
            p.IsCompleted ? U.H(6, U.Icon("\uE73E", 14, Play.Success), U.Strong("Completed", 14, Play.SuccessLip)) : U.Chunky("Mark as completed", () => S.MarkCompleted(Current), Chunk.Success, glyph: "\uE73E"),
            S.Media.PlayablePath(p.YoutubeVideoId) is not null
                ? U.Button(_useDownload ? "Play on YouTube" : "Play download", () => { _useDownload = !_useDownload; Leave(); Render(); })
                : U.Button("Download", () => _ = Download(), glyph: ""),
            U.Button("Open on YouTube", () => Platform.Shell.Open($"https://www.youtube.com/watch?v={p.YoutubeVideoId}"), glyph: ""));

        var left = _left = U.V(14, header, _banner, player, controls);
        var pivot = new Pivot();
        pivot.Items.Add(new PivotItem { Header = "Summary", Content = new ScrollViewer { Content = _summaryHost } });
        pivot.Items.Add(new PivotItem { Header = "Notes", Content = _notes });
        pivot.Items.Add(new PivotItem { Header = "Chat", Content = ChatPanel() });
        RenderSummary(); RenderChat(); RenderBanner(); UpdateChip();
        var grid = U.Columns(left, U.Card(pivot, 12, 20), 420);
        return new Border { Padding = new Thickness(24), Child = grid };
    }

    public override void Refresh()
    {
        UpdateChip();
        if (SummarySignature() != _summarySignature) RenderSummary();
        if (ChatSignature() != _chatSignature) RenderChat();
        if (BannerSignature() != _bannerSignature) RenderBanner();
    }

    /// Moves the player surface into a full-window layer (and back), with the window in full screen.
    public void SetFullScreen(bool on, bool fromWeb = false)
    {
        if (on == _fullScreen || _player is null || _left is null) return;
        _fullScreen = on;
        if (on)
        {
            _normal = Content;
            U.Detach(_player);
            _player.Height = double.NaN;
            _player.CornerRadius = new CornerRadius(0);
            var layer = new Grid { Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black) };
            layer.Children.Add(_player);
            // YouTube's own full screen brings its own exit control; ours needs a visible way back.
            if (!fromWeb)
                layer.Children.Add(U.Chunky("", () => SetFullScreen(false), Chunk.Secondary, glyph: "\uE73F").With(b =>
                {
                    b.HorizontalAlignment = HorizontalAlignment.Right; b.VerticalAlignment = VerticalAlignment.Top; b.Margin = new Thickness(16);
                    U.AutomationName(b, "Exit full screen"); ToolTipService.SetToolTip(b, "Exit full screen (Esc)");
                }));
            var escape = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
            escape.Invoked += (_, e) => { e.Handled = true; SetFullScreen(false); };
            layer.KeyboardAccelerators.Add(escape);
            layer.PreviewKeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Escape) { e.Handled = true; SetFullScreen(false); } };
            Content = layer;
            W.SetFullScreen(true);
            (_media as Control)?.Focus(FocusState.Programmatic);
        }
        else
        {
            if (!fromWeb && _web?.CoreWebView2 is { ContainsFullScreenElement: true } core)
                _ = core.ExecuteScriptAsync("document.fullscreenElement && document.exitFullscreen()");
            U.Detach(_player);
            _player.Height = 460;
            _player.CornerRadius = new CornerRadius(18);
            _left.Children.Insert(Math.Min(2, _left.Children.Count), _player);
            Content = _normal;
            W.SetFullScreen(false);
        }
    }

    private void UpdateChip()
    {
        var goal = S.HabitSettings.CurrentDailyGoalMinutes;
        _chip.Text = $"Today {S.TodayWatchedMinutes}/{goal:0} min" + (S.IsTracking ? $" · session {U.Clock(S.CurrentSessionSeconds)}" : "");
    }

    // MARK: Playback surfaces

    private UIElement PlayerSurface()
    {
        var p = Current;
        if (_useDownload && S.Media.PlayablePath(p.YoutubeVideoId) is { } path)
        {
            _media = new MediaPlayerElement { AreTransportControlsEnabled = true, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform };
            // IsFullWindow alone only covers the window's content; the button and double-click take the
            // whole display through the window's FullScreen presenter instead.
            _media.RegisterPropertyChangedCallback(MediaPlayerElement.IsFullWindowProperty, (sender, _) =>
            {
                if (sender is not MediaPlayerElement { IsFullWindow: true } element) return;
                element.IsFullWindow = false;
                SetFullScreen(!_fullScreen);
            });
            _media.DoubleTapped += (_, e) => { e.Handled = true; SetFullScreen(!_fullScreen); };
            var player = new MediaPlayer { Source = MediaSource.CreateFromUri(new Uri(path)) };
            _media.SetMediaPlayer(player);
            var dispatcher = App.Current.Dispatcher;
            player.MediaOpened += (s, _) => dispatcher.TryEnqueue(() =>
            {
                var duration = s.PlaybackSession.NaturalDuration.TotalSeconds;
                S.UpdateDuration(p.Id, duration);
                if (!_seeked && Current.LastPlaybackPosition > 1 && Current.LastPlaybackPosition < duration - 5)
                    s.PlaybackSession.Position = TimeSpan.FromSeconds(Current.LastPlaybackPosition);
                _seeked = true;
            });
            player.PlaybackSession.PlaybackStateChanged += (s, _) => dispatcher.TryEnqueue(() =>
                S.HandlePlaybackState(Current, s.PlaybackState == MediaPlaybackState.Playing));
            player.PlaybackSession.PositionChanged += (s, _) =>
            {
                var position = s.Position.TotalSeconds;
                var muted = player.IsMuted || player.Volume <= 0.001;
                dispatcher.TryEnqueue(() => { if (_media is not null) { S.PlayerMuted = muted; S.UpdatePlaybackPosition(p.Id, position); } });
            };
            player.MediaEnded += (_, _) => dispatcher.TryEnqueue(() => S.MarkCompleted(Current, manual: false));
            return _media;
        }
        _web = new WebView2();
        _ = LoadYouTube(_web, p);
        return _web;
    }

    private async Task LoadYouTube(WebView2 web, Podcast p)
    {
        try
        {
            await web.EnsureCoreWebView2Async();
            var folder = Path.Combine(Path.GetTempPath(), "PodTrackio", "player");
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(Path.Combine(folder, "player.html"), PlayerDocument);
            web.CoreWebView2.SetVirtualHostNameToFolderMapping(Host, folder, CoreWebView2HostResourceAccessKind.Allow);
            web.CoreWebView2.Settings.AreDevToolsEnabled = false;
            web.CoreWebView2.WebMessageReceived += (_, e) => OnPlayerMessage(e.WebMessageAsJson);
            // Without this handler WebView2 only fills its own control when YouTube asks for full screen.
            web.CoreWebView2.ContainsFullScreenElementChanged += (core, _) => SetFullScreen(core.ContainsFullScreenElement, fromWeb: true);
            var start = double.IsFinite(p.LastPlaybackPosition) ? (int)Math.Clamp(p.LastPlaybackPosition, 0, 604_800) : 0;
            web.CoreWebView2.Navigate($"https://{Host}/player.html?v={Uri.EscapeDataString(p.YoutubeVideoId)}&t={start}");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _chatError = null;
            _banner.Content = U.Info("The YouTube player could not start. Install the Microsoft Edge WebView2 Runtime, or download the episode to watch offline. " + e.Message, InfoBarSeverity.Error);
        }
    }

    private void OnPlayerMessage(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var name = doc.RootElement.GetProperty("name").GetString();
        var value = doc.RootElement.GetProperty("value");
        switch (name)
        {
            case "timeUpdate" when value.ValueKind == JsonValueKind.Number: S.UpdatePlaybackPosition(_podcast.Id, value.GetDouble()); break;
            case "durationReady" when value.ValueKind == JsonValueKind.Number: S.UpdateDuration(_podcast.Id, value.GetDouble()); break;
            case "playStateChange": S.HandlePlaybackState(Current, value.GetString() == "playing"); break;
            case "muted": S.PlayerMuted = value.ValueKind == JsonValueKind.True; break;
            case "playerError":
                _banner.Content = U.Info("YouTube can't play this video here (it may be private or block embedding). Download it, or open it on YouTube.", InfoBarSeverity.Warning);
                break;
        }
    }

    /// The macOS player document (YouTubeWebView.swift) with WebView2 messaging; the video id is validated in JS.
    private const string PlayerDocument = """
        <!doctype html><html><head><meta name="viewport" content="width=device-width,initial-scale=1">
        <meta name="referrer" content="strict-origin-when-cross-origin">
        <style>html,body,#player{width:100%;height:100%;margin:0;background:#000;overflow:hidden}</style></head>
        <body><div id="player"></div><script>
        var params=new URLSearchParams(location.search), videoID=params.get('v')||'', start=parseInt(params.get('t')||'0',10)||0;
        var player, wantPlay=false;
        function post(name,value){window.chrome.webview.postMessage({name:name,value:value});}
        window.podTrackioPlay=function(){wantPlay=true;if(player&&player.playVideo)player.playVideo();};
        window.podTrackioSeek=function(seconds){if(player&&player.seekTo)player.seekTo(seconds,true);};
        function report(){if(player&&player.getCurrentTime&&player.getPlayerState){
            var time=player.getCurrentTime(), duration=player.getDuration();
            if(player.isMuted&&player.getVolume)post('muted',player.isMuted()||player.getVolume()===0);
            if(Number.isFinite(time))post('timeUpdate',time);
            if(Number.isFinite(duration)&&duration>0)post('durationReady',duration);
            post('playStateChange',player.getPlayerState()===1?'playing':'paused');}}
        function onYouTubeIframeAPIReady(){if(!/^[A-Za-z0-9_-]{11}$/.test(videoID)){post('playerError','invalid');return;}
            player=new YT.Player('player',{videoId:videoID,width:'100%',height:'100%',
            playerVars:{start:Math.min(604800,Math.max(0,start)),playsinline:1,fs:1,origin:location.origin+'/',rel:0},events:{
            onReady:function(){post('playerReady','ready');if(wantPlay)player.playVideo();report();},
            onStateChange:report,onError:function(e){post('playerError',String(e.data));}}});}
        setInterval(report,1000);
        </script><script src="https://www.youtube.com/iframe_api" onerror="post('playerError','network')"></script></body></html>
        """;

    private async Task Download()
    {
        try
        {
            await S.Download(Current);
            if (S.Media.PlayablePath(_podcast.YoutubeVideoId) is not null) Render();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (e is not OperationCanceledException) _banner.Content = U.Info(e.Message, InfoBarSeverity.Error, "Download failed");
        }
    }

    public override void Leave()
    {
        if (_fullScreen) SetFullScreen(false);
        SaveNotes();
        if (S.IsTracking && S.SelectedPodcast?.Id == _podcast.Id) S.StopTracking();
        if (_media?.MediaPlayer is { } player) { player.Pause(); player.Dispose(); }
        _media = null;
        _web?.Close();
        _web = null;
    }

    // MARK: Focus promise banner

    private string BannerSignature() => $"{S.CompletedCommitment?.Id}|{S.ActiveCommitment?.Id}|{(int)(S.ActiveCommitment?.RemainingSeconds ?? 0) / 60}";

    private void RenderBanner()
    {
        _bannerSignature = BannerSignature();
        if (S.CompletedCommitment is { } done)
            _banner.Content = new InfoBar
            {
                IsOpen = true, Severity = InfoBarSeverity.Success, Title = "Promise kept",
                Message = $"You finished {done.TargetSeconds / 60:0} focused minutes.",
                ActionButton = U.Button("Keep going 10 min", () => S.ExtendCommitment(10)),
            };
        else if (S.ActiveCommitment is { } active && active.PodcastID == _podcast.Id)
            _banner.Content = U.Info($"{Math.Ceiling(active.RemainingSeconds / 60)} focused minutes left. Time counts only while the video plays.");
        else if (_banner.Content is InfoBar { Severity: InfoBarSeverity.Success or InfoBarSeverity.Informational }) _banner.Content = null;
    }

    // MARK: Summary (routed to the Mac)

    private string SummarySignature()
    {
        var s = S.Summary(_podcast.Id);
        return $"{s?.GeneratedAt}|{s?.ActionPlan.Count(a => a.IsCompleted)}|{S.SummaryInFlightFor}|{S.SummaryStatus}|{S.SummaryError}";
    }

    private void RenderSummary()
    {
        _summarySignature = SummarySignature();
        var panel = U.V(12);
        var busy = S.SummaryInFlightFor == _podcast.Id;
        var summary = S.Summary(_podcast.Id);
        if (busy)
            panel.Children.Add(U.V(8, U.H(10, new ProgressRing { IsActive = true, Width = 18, Height = 18 }, U.Text(S.SummaryStatus)),
                U.Button("Cancel", S.CancelSummary)));
        else
            panel.Children.Add(U.H(8, U.Button(summary is null ? "Generate summary" : "Regenerate", () => _ = S.GenerateSummary(Current), primary: summary is null, glyph: ""),
                S.SummaryInFlightFor is not null ? U.Caption("Another summary is in progress.") : null));
        if (S.SummaryError is { } error && !busy) panel.Children.Add(U.Info(error, InfoBarSeverity.Warning));
        if (summary is null)
        {
            panel.Children.Add(U.Text("Summaries are written by Apple Intelligence on your PodTrackio Mac (or your team's Mac). Windows sends the request and shows the result here.", 13, secondary: true));
            _summaryHost.Content = panel;
            return;
        }
        panel.Children.Add(U.Text(summary.Brief, 14));
        if (summary.KeyTopics.Count > 0)
        {
            panel.Children.Add(U.Heading("Key topics"));
            foreach (var t in summary.KeyTopics) panel.Children.Add(Point(t.Title, t.Explanation, t.TimestampSeconds));
        }
        foreach (var section in summary.Sections)
        {
            panel.Children.Add(U.Heading(section.Title));
            if (section.Introduction is { Length: > 0 } intro) panel.Children.Add(U.Text(intro, 13, secondary: true));
            foreach (var point in section.Points) panel.Children.Add(Point(point.Title, point.Explanation, point.TimestampSeconds));
        }
        if (summary.MajorTakeaways.Count > 0)
        {
            panel.Children.Add(U.Heading("Takeaways"));
            foreach (var t in summary.MajorTakeaways) panel.Children.Add(Point(t.Title, t.Explanation, null));
        }
        if (summary.ActionPlan.Count > 0)
        {
            panel.Children.Add(U.Heading("Action plan"));
            foreach (var step in summary.ActionPlan)
            {
                var box = new CheckBox { Content = U.V(2, U.Text(step.Title, 14, true), U.Caption(step.Detail)), IsChecked = step.IsCompleted };
                box.Click += (_, _) => S.ToggleAction(_podcast.Id, step.Id);
                panel.Children.Add(box);
            }
        }
        panel.Children.Add(U.Caption($"{summary.Model} · {summary.GeneratedAt.LocalDateTime:MMM d, HH:mm}"));
        _summaryHost.Content = panel;
    }

    private UIElement Point(string title, string text, double? timestamp)
    {
        var block = U.V(2, U.Text(title, 14, true), U.Text(text, 13, secondary: true));
        if (timestamp is { } t && _web is not null)
            block.Children.Add(new HyperlinkButton { Content = U.Clock(t), Padding = new Thickness(0) }.With(b => b.Click += async (_, _) =>
            {
                if (_web?.CoreWebView2 is { } core) await core.ExecuteScriptAsync($"window.podTrackioSeek({t.ToString(System.Globalization.CultureInfo.InvariantCulture)})");
            }));
        return block;
    }

    // MARK: Quirky chat (routed to the Mac)

    private UIElement ChatPanel()
    {
        var input = new TextBox { PlaceholderText = "Ask Quirky about this episode…", AcceptsReturn = false, TextWrapping = TextWrapping.Wrap };
        var model = new ComboBox { ItemsSource = QuirkyModel.All.Select(QuirkyModel.Title).ToList(), SelectedIndex = Array.IndexOf(QuirkyModel.All, S.Preferences.QuirkyModel) };
        var style = new ComboBox { ItemsSource = QuirkyAnswerStyle.All.Select(QuirkyAnswerStyle.Title).ToList(), SelectedIndex = Array.IndexOf(QuirkyAnswerStyle.All, S.Preferences.QuirkyStyle) };
        model.SelectionChanged += (_, _) => S.SavePreferences(p => p.QuirkyModel = QuirkyModel.All[Math.Max(0, model.SelectedIndex)]);
        style.SelectionChanged += (_, _) => S.SavePreferences(p => p.QuirkyStyle = QuirkyAnswerStyle.All[Math.Max(0, style.SelectedIndex)]);
        async Task Send()
        {
            var question = input.Text.Trim();
            if (question.Length == 0 || _asking) return;
            input.Text = "";
            _asking = true; _chatError = null;
            S.AppendQuirkyMessage(new QuirkyChatMessage { Role = "user", Text = question }, _podcast.Id);
            try
            {
                var reply = await S.AskQuirky(Current, question, _ => { }, CancellationToken.None);
                S.AppendQuirkyMessage(new QuirkyChatMessage { Role = "quirky", Text = reply.Text, Model = S.Preferences.QuirkyModel, Source = reply.Source, AnswerStyle = S.Preferences.QuirkyStyle }, _podcast.Id);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { _chatError = e is OperationCanceledException ? "Cancelled." : e.Message; }
            finally { _asking = false; RenderChat(); }
        }
        input.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; _ = Send(); } };
        var grid = new Grid { RowSpacing = 10 };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(new ScrollViewer { Content = _chatList, MinHeight = 300 });
        var composer = U.V(8, input, U.H(8, model, style, U.Button("Send", () => _ = Send(), primary: true, glyph: ""),
            U.Button("Clear", () => S.ClearQuirkyConversation(_podcast.Id))));
        Grid.SetRow(composer, 1);
        grid.Children.Add(composer);
        return grid;
    }

    private string ChatSignature() => $"{S.QuirkyMessages(_podcast.Id).Count}|{_asking}|{_chatError}";

    private void RenderChat()
    {
        _chatSignature = ChatSignature();
        _chatList.Children.Clear();
        var messages = S.QuirkyMessages(_podcast.Id);
        if (messages.Count == 0)
            _chatList.Children.Add(U.Text("Quirky answers from this episode's transcript. Questions are answered by your PodTrackio Mac.", 13, secondary: true));
        foreach (var m in messages)
        {
            var mine = m.Role == "user";
            _chatList.Children.Add(new Border
            {
                Padding = new Thickness(12), CornerRadius = new CornerRadius(12), MaxWidth = 360,
                HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Background = mine ? U.Tint : U.Solid(U.TrackColor),
                Child = new TextBlock { Text = m.Text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Foreground = U.Solid(mine ? Microsoft.UI.Colors.White : U.PrimaryText) },
            });
        }
        if (_asking) _chatList.Children.Add(U.H(8, new ProgressRing { IsActive = true, Width = 16, Height = 16 }, U.Caption("Waiting for your Mac…")));
        if (_chatError is { } error) _chatList.Children.Add(U.Info(error, InfoBarSeverity.Warning));
    }
}
