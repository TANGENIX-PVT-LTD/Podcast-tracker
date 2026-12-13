using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodTrackio.App.Platform;
using PodTrackio.Core.Models;
using PodTrackio.Core.Services;

namespace PodTrackio.App.Ui;

/// <summary>Port of SettingsView.swift: account, appearance, keys, downloads, reminders, categories and data.</summary>
public sealed class SettingsView : ViewBase
{
    protected override string Signature() => string.Join("|", S.Categories.Count, string.Join(",", S.Categories.Select(c => c.Name + c.ColorToken)), S.Media.UsedBytes, S.Auth.Email);

    protected override UIElement Build() => U.Page(U.V(18,
        U.Title("Settings"), Account(), Appearance(), Keys(), Downloads(), Reminders(), Categories(), Data()));

    private static UIElement Section(string title, params UIElement?[] rows) => U.Card(U.V(12, new[] { (UIElement)U.Heading(title) }.Concat(rows.Where(r => r is not null)).ToArray()!));

    private UIElement Account() => Section("Account",
        U.Text(S.Auth.Email ?? S.Auth.DisplayName ?? "Signed in"),
        U.Caption(S.LastSyncedAt is { } synced ? $"Last synced {synced.LocalDateTime:t}" : "Syncs with your Mac, iPhone and Android devices."),
        U.H(10, U.Button("Sync now", () => _ = S.RefreshCloudData(), glyph: ""),
            U.Button("Sign out", async () =>
            {
                if (XamlRoot is not null && await U.Confirm(XamlRoot, "Sign out?", "Your library stays on this PC and syncs again when you sign back in.", "Sign out")) S.Auth.SignOut();
            })));

    private static UIElement Appearance()
    {
        var theme = new ComboBox { Header = "Theme", ItemsSource = AppTheme.All.Select(t => t.Title).ToList(), SelectedIndex = Array.FindIndex(AppTheme.All, t => t.Id == AppTheme.Find(S.Preferences.Theme).Id), MinWidth = 200 };
        theme.SelectionChanged += (_, _) => App.Current.ApplyTheme(AppTheme.All[Math.Max(0, theme.SelectedIndex)].Id);
        var login = new ToggleSwitch { Header = "Open PodTrackio when you sign in to Windows", IsOn = Shell.LaunchAtLogin };
        login.Toggled += (_, _) => { Shell.LaunchAtLogin = login.IsOn; S.SavePreferences(p => p.LaunchAtLogin = login.IsOn); };
        var focus = new NumberBox { Header = "Focus session length (minutes)", Value = S.Preferences.FocusMinutes, Minimum = 5, Maximum = 120, SmallChange = 5, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, Width = 220 };
        focus.ValueChanged += (_, e) => { if (double.IsFinite(e.NewValue)) S.SavePreferences(p => p.FocusMinutes = (int)e.NewValue); };
        return Section("General", theme, login, focus, U.Caption("Closing the window keeps PodTrackio in the notification area so reminders and focus sessions keep working."));
    }

    private UIElement Keys()
    {
        UIElement KeyRow(string label, string account, string help, Func<string, Task>? test)
        {
            var box = new PasswordBox { Header = label, PlaceholderText = S.Secrets.Get(account) is null ? "Not set" : "Saved in Windows Credential Manager", Width = 420 };
            var status = U.Caption(help);
            return U.V(6, box, U.H(8,
                U.Button("Save", async () =>
                {
                    var value = box.Password.Trim();
                    if (value.Length == 0) return;
                    try
                    {
                        if (test is not null) await test(value);
                        S.Secrets.Set(account, value);
                        box.Password = ""; box.PlaceholderText = "Saved in Windows Credential Manager";
                        status.Text = "Saved.";
                    }
                    catch (Exception e) when (e is not OutOfMemoryException) { status.Text = e.Message; }
                }, primary: true),
                U.Button("Remove", () => { S.Secrets.Remove(account); box.PlaceholderText = "Not set"; status.Text = "Removed."; })), status);
        }
        return Section("API keys",
            KeyRow("Groq API key", SecretAccounts.Groq, "Used by Brain, with your own key, like on the Mac.", key => S.Groq.TestConnection(key)),
            KeyRow("TranscriptAPI key", SecretAccounts.TranscriptAPI, "Optional. Fetches transcripts that travel with summary requests to your Mac.", null),
            U.Caption("Summaries and Quirky answers are written on your PodTrackio Mac with Apple Intelligence. This PC never runs them locally."));
    }

    private static UIElement Downloads()
    {
        var media = S.Media;
        var qualities = Enum.GetValues<DownloadQuality>();
        var quality = new ComboBox { Header = "Download quality", ItemsSource = qualities.Select(q => q.Title()).ToList(), SelectedIndex = Array.IndexOf(qualities, media.Settings.Quality), MinWidth = 220 };
        quality.SelectionChanged += (_, _) => media.SetQuality(qualities[Math.Max(0, quality.SelectedIndex)]);
        var tools = media.Tools;
        return Section("Downloads", quality,
            U.Text($"{media.UsedBytes / 1_073_741_824.0:0.00} GB of {DownloadSettings.StorageLimitBytes / 1_073_741_824} GB used"),
            U.Bar((double)media.UsedBytes / DownloadSettings.StorageLimitBytes),
            U.Caption("Downloads are removed 7 days after you finish an episode."),
            U.Caption(tools.YtDlp is null ? "yt-dlp is missing from this build, so downloads are unavailable." : "yt-dlp is bundled."),
            U.Caption(tools.Ffmpeg is null ? "720p and 1080p need ffmpeg (winget install Gyan.FFmpeg). 480p Saver works without it." : "ffmpeg found: all qualities available."),
            U.Button("Open downloads folder", () => Shell.Reveal(media.Root), glyph: ""));
    }

    private static UIElement Reminders()
    {
        var prefs = S.NotificationPreferences;
        var enabled = new ToggleSwitch { Header = "Learning reminders", IsOn = prefs.IsEnabled };
        enabled.Toggled += (_, _) => S.SaveNotificationPreferences(p => p.IsEnabled = enabled.IsOn);
        TimePicker Time(string header, NotificationPreferences.TimeOfDay value, Action<NotificationPreferences, TimeSpan> set)
        {
            var picker = new TimePicker { Header = header, Time = value.AsTimeSpan, MinuteIncrement = 5 };
            picker.TimeChanged += (_, e) => S.SaveNotificationPreferences(p => set(p, e.NewTime));
            return picker;
        }
        var quiet = new ToggleSwitch { Header = "Quiet hours", IsOn = prefs.QuietHoursEnabled };
        quiet.Toggled += (_, _) => S.SaveNotificationPreferences(p => p.QuietHoursEnabled = quiet.IsOn);
        return Section("Reminders", enabled,
            U.H(12,
                Time("Morning", prefs.Morning, (p, t) => p.Morning = new(t.Hours, t.Minutes)),
                Time("Afternoon", prefs.Afternoon, (p, t) => p.Afternoon = new(t.Hours, t.Minutes)),
                Time("Evening", prefs.Evening, (p, t) => p.Evening = new(t.Hours, t.Minutes))),
            quiet,
            U.H(12,
                Time("Quiet from", prefs.QuietHoursStart, (p, t) => p.QuietHoursStart = new(t.Hours, t.Minutes)),
                Time("Until", prefs.QuietHoursEnd, (p, t) => p.QuietHoursEnd = new(t.Hours, t.Minutes))),
            U.Caption("Reminders skip days when today's goal is already done."));
    }

    private UIElement Categories()
    {
        var list = U.V(8);
        foreach (var c in S.Categories)
        {
            var name = new TextBox { Text = c.Name, Width = 220 };
            var color = new ComboBox { ItemsSource = LearningCategory.ColorTokens, SelectedItem = c.ColorToken, Width = 120 };
            var status = U.Caption("");
            list.Children.Add(U.V(4, U.H(8, name, color,
                U.Button("Save", () =>
                {
                    try { S.UpdateCategory(c.Id, name.Text, color.SelectedItem as string ?? c.ColorToken); status.Text = ""; }
                    catch (CategoryValidationException e) { status.Text = e.Message; }
                }),
                U.Button("↑", () => S.MoveCategory(c.Id, -1)), U.Button("↓", () => S.MoveCategory(c.Id, 1)),
                c.Id == LearningCategory.GeneralID ? null : U.Button("Delete", async () =>
                {
                    if (XamlRoot is not null && await U.Confirm(XamlRoot, $"Delete {c.Name}?", "Its episodes move to General.", "Delete"))
                        try { S.DeleteCategory(c.Id, LearningCategory.GeneralID); } catch (CategoryValidationException e) { status.Text = e.Message; }
                })), status));
        }
        var newName = new TextBox { PlaceholderText = "New category", Width = 220 };
        var error = U.Caption("");
        list.Children.Add(U.H(8, newName, U.Button("Add", () =>
        {
            try { S.CreateCategory(newName.Text, "book.closed.fill", "blue"); newName.Text = ""; error.Text = ""; }
            catch (CategoryValidationException e) { error.Text = e.Message; }
        }, glyph: "")));
        list.Children.Add(error);
        return Section("Categories", list);
    }

    private UIElement Data() => Section("Data",
        U.Caption("Your library is cached in %LOCALAPPDATA%\\PodTrackio and syncs to your account."),
        U.H(10, U.Button("Open data folder", () => Shell.Reveal(S.Store.Root), glyph: ""),
            U.Button("Reset local data", async () =>
            {
                if (XamlRoot is null || !await U.Confirm(XamlRoot, "Reset local data?", "This deletes the local cache and downloads on this PC. Your synced library stays in your account and returns after the next sync. This cannot be undone.", "Reset")) return;
                S.Store.ResetAllData();
                S.Load();
                await S.RefreshCloudData();
                W.Render();
            })),
        U.Caption($"PodTrackio for Windows {typeof(App).Assembly.GetName().Version?.ToString(3)}"));
}
