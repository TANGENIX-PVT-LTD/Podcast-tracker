using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using PodTrackio.Core.Models;

namespace PodTrackio.App.Ui;

/// <summary>
/// Port of BrainView.swift: the same BrainCanvas (d3) files in WebView2, plus the Brain chat.
/// canvas.js already falls back to window.BrainCanvasNative.selectNode, which the injected shim
/// forwards to the host through chrome.webview.
/// </summary>
public sealed class BrainView : ViewBase
{
    private const string Host = "brain.podtrackio.local";
    private const string Shim = "window.BrainCanvasNative={selectNode:function(id){window.chrome.webview.postMessage({type:'select',id:String(id)});}};";
    private readonly TextBox _question = new() { AcceptsReturn = false, TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _mode = new() { ItemsSource = BrainMode.All.Select(BrainMode.Title).ToList(), SelectedIndex = 0 };
    private readonly StackPanel _messages = new() { Spacing = 12 };
    private readonly ContentControl _selection = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _count = U.Caption("");
    private WebView2? _web;
    private bool _canvasReady;
    private string? _messagesSignature, _payload;
    private List<BrainSource> _documents = [];

    private static Core.Services.BrainService Brain => App.Current.Brain;
    private string Mode => BrainMode.All[Math.Max(0, _mode.SelectedIndex)];

    public BrainView()
    {
        _mode.SelectionChanged += (_, _) => _question.PlaceholderText = BrainMode.Placeholder(Mode);
        _question.PlaceholderText = BrainMode.Placeholder(BrainMode.Ask);
        _question.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; _ = Ask(); } };
    }

    protected override UIElement Build()
    {
        RebuildSources();
        var canvasFolder = Path.Combine(AppContext.BaseDirectory, "BrainCanvas");
        UIElement canvas;
        if (File.Exists(Path.Combine(canvasFolder, "index.html")))
        {
            _web = new WebView2();
            _ = LoadCanvas(_web, canvasFolder);
            canvas = _web;
        }
        else canvas = U.Info("The Brain canvas files are missing from this build.", InfoBarSeverity.Error);

        var canvasCard = new Grid { MinHeight = 520 };
        canvasCard.Children.Add(new Border { CornerRadius = new CornerRadius(16), Child = canvas });
        _selection.VerticalAlignment = VerticalAlignment.Bottom;
        _selection.Margin = new Thickness(16);
        canvasCard.Children.Add(_selection);

        RenderMessages();
        var composer = U.V(8, _mode, _question,
            U.H(8, U.Button("Send", () => _ = Ask(), primary: true, glyph: ""), U.Button("Clear chat", Brain.Clear)));
        var chat = new Grid { RowSpacing = 12 };
        chat.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        chat.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        chat.Children.Add(new ScrollViewer { Content = _messages });
        Grid.SetRow(composer, 1);
        chat.Children.Add(composer);

        var layout = U.Columns(U.V(12, U.H(12, U.Title("Brain"), _count), canvasCard), U.Card(chat, 14), 440);
        return new Border { Padding = new Thickness(24), Child = layout };
    }

    private void RebuildSources()
    {
        Brain.Rebuild(S.BrainSources(Brain.State.Messages));
        var seen = new HashSet<string>();
        _documents = Brain.Sources.Where(s => seen.Add($"{s.PodcastID}:{s.Kind}"))
            .OrderBy(s => s.Title, StringComparer.Ordinal).ThenBy(s => s.Kind, StringComparer.Ordinal).ToList();
        _count.Text = $"{_documents.Select(d => d.PodcastID).Distinct().Count()} episodes · {_documents.Count} documents";
    }

    private async Task LoadCanvas(WebView2 web, string folder)
    {
        try
        {
            await web.EnsureCoreWebView2Async();
            var core = web.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping(Host, folder, CoreWebView2HostResourceAccessKind.Allow);
            await core.AddScriptToExecuteOnDocumentCreatedAsync(Shim);
            core.WebMessageReceived += (_, e) =>
            {
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                if (doc.RootElement.TryGetProperty("id", out var id) && _documents.FirstOrDefault(d => d.Id == id.GetString()) is { } source) Select(source);
            };
            core.NavigationCompleted += async (_, _) => { _canvasReady = true; await PushPayload(force: true); };
            core.Navigate($"https://{Host}/index.html");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _selection.Content = U.Info("Brain canvas needs the Microsoft Edge WebView2 Runtime. " + e.Message, InfoBarSeverity.Error);
        }
    }

    private async Task PushPayload(bool force = false)
    {
        if (!_canvasReady || _web?.CoreWebView2 is not { } core) return;
        var dark = ActualTheme == ElementTheme.Dark;
        var reduce = !new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
        var json = new BrainCanvasPayload(_documents, dark, reduce).ToJson();
        if (!force && json == _payload) return;
        _payload = json;
        await core.ExecuteScriptAsync($"window.brainGraph&&window.brainGraph.setData({json});");
    }

    private void Select(BrainSource source)
    {
        _selection.Content = U.Card(U.V(8,
            U.Caption(source.Kind),
            U.Text(source.Title, 16, true),
            U.H(8,
                U.Button("Read", () => _ = Read(source)),
                U.Button("Ask Brain", () => { _question.Text = $"What are the key lessons from {source.Title}?"; _mode.SelectedIndex = 0; _question.Focus(FocusState.Programmatic); }, primary: true),
                U.Button("Close", () => _selection.Content = null))), 14);
    }

    private async Task Read(BrainSource source)
    {
        if (XamlRoot is null) return;
        var text = string.Join("\n\n", Brain.Sources.Where(s => s.PodcastID == source.PodcastID && s.Kind == source.Kind).Select(s => s.Text));
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = $"{source.Title} · {source.Kind}", CloseButtonText = "Close",
            Content = new ScrollViewer { MaxHeight = 520, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true } },
        };
        await dialog.ShowAsync();
    }

    private async Task Ask()
    {
        var question = _question.Text;
        if (Brain.Busy || (question.Trim().Length == 0 && !BrainMode.AllowsEmptyPrompt(Mode))) return;
        _question.Text = "";
        var weekAgo = DateTimeOffset.Now.AddDays(-7);
        var recent = S.Podcasts.Where(p => (p.LastWatchedDate ?? DateTimeOffset.MinValue) > weekAgo).Select(p => p.Title).ToList();
        await Brain.Ask(question, Mode, S.Preferences.QuirkyModel, S.Preferences.QuirkyStyle, recent);
        RebuildSources();
        await PushPayload();
    }

    public override void Refresh()
    {
        if (MessagesSignature() != _messagesSignature) RenderMessages();
    }

    private string MessagesSignature() => $"{Brain.State.Messages.Count}|{Brain.Busy}|{Brain.Error}|{Brain.NeedsKey}";

    private void RenderMessages()
    {
        _messagesSignature = MessagesSignature();
        _messages.Children.Clear();
        if (Brain.State.Messages.Count == 0)
            _messages.Children.Add(U.Text("Ask across everything you've learned. Answers cite the summaries, transcripts and chats they come from. Brain uses your own Groq key.", 13, secondary: true));
        foreach (var m in Brain.State.Messages)
        {
            var mine = m.Role == "user";
            var body = U.V(6, new TextBlock { Text = m.Text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
            if (!mine && m.Sources.Count > 0)
            {
                var cited = BrainCitations.Cited(m.Text);
                var lines = m.Sources.Select((s, i) => (s, i + 1)).Where(x => cited.Count == 0 || cited.Contains(x.Item2))
                    .Select(x => $"[S{x.Item2}] {x.s.Title} · {x.s.Kind}");
                body.Children.Add(U.Caption(string.Join("\n", lines)));
            }
            _messages.Children.Add(new Border
            {
                Padding = new Thickness(12), CornerRadius = new CornerRadius(12),
                HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
                Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[mine ? "AccentFillColorTertiaryBrush" : "SubtleFillColorSecondaryBrush"],
                Child = body,
            });
        }
        if (Brain.Busy) _messages.Children.Add(U.H(8, new ProgressRing { IsActive = true, Width = 16, Height = 16 }, U.Caption("Thinking…")));
        if (Brain.NeedsKey) _messages.Children.Add(new InfoBar
        {
            IsOpen = true, Severity = InfoBarSeverity.Warning, Title = "Add your Groq key", Message = "Brain answers with your own Groq API key, like on the Mac.",
            ActionButton = U.Button("Open Settings", () => W.Navigate("settings")),
        });
        if (Brain.Error is { } error) _messages.Children.Add(U.Info(error, InfoBarSeverity.Error));
    }

    public override void Leave()
    {
        _web?.Close();
        _web = null;
    }
}
