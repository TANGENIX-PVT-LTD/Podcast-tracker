using System.Diagnostics;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using PodTrackio.Core;
using PodTrackio.Core.Models;

namespace PodTrackio.App.Platform;

/// <summary>Toasts through the Windows App SDK (replacing UNUserNotificationCenter).</summary>
public static class Toasts
{
    private static bool _registered;

    public static void Register(Action<string> onActivated)
    {
        try
        {
            AppNotificationManager.Default.NotificationInvoked += (_, e) => onActivated(e.Argument);
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch (Exception e) { Debug.WriteLine("Notifications unavailable: " + e.Message); }
    }

    public static void Show(string title, string body, string argument = "open")
    {
        if (!_registered) return;
        try
        {
            var notification = new AppNotificationBuilder().AddArgument("action", argument).AddText(title).AddText(body).BuildNotification();
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception e) { Debug.WriteLine("Toast failed: " + e.Message); }
    }

    public static void Unregister()
    {
        if (!_registered) return;
        try { AppNotificationManager.Default.Unregister(); } catch (Exception e) { Debug.WriteLine(e.Message); }
    }
}

/// <summary>
/// Learning reminders. A simplified HabitReminderPlanner: at most the three daily slots from
/// NotificationPreferences, only on enabled weekdays, outside quiet hours, and only while today's
/// goal is still open. Windows checks once a minute while PodTrackio runs (it lives in the tray).
/// </summary>
public sealed class ReminderScheduler(AppState state)
{
    private readonly HashSet<string> _sent = [];

    public void Tick(DateTimeOffset now)
    {
        var prefs = state.NotificationPreferences;
        if (!prefs.IsEnabled || state.StreakProtectedToday || state.IsTracking) return;
        var local = now.LocalDateTime;
        var weekday = (int)local.DayOfWeek + 1; // Swift Calendar: 1 = Sunday.
        if (!prefs.EnabledWeekdays.Contains(weekday) || prefs.IsQuiet(local.TimeOfDay)) return;
        var day = LearningCalendar.DateKey(now);
        foreach (var (slot, time) in new[] { ("morning", prefs.Morning), ("afternoon", prefs.Afternoon), ("evening", prefs.Evening) })
        {
            var due = local.Date + time.AsTimeSpan;
            if (local < due || local > due.AddMinutes(30) || !_sent.Add($"{day}/{slot}")) continue;
            var next = state.NextPodcast;
            var remaining = state.TodayRemainingMinutes;
            Toasts.Show(slot == "evening" ? "Protect your streak" : "Time to learn",
                next is null ? $"{remaining} minutes left in today's goal." : $"{remaining} minutes left today. Next up: {next.Title}", "resume");
        }
    }
}

/// <summary>The notification-area icon that replaces the macOS menu bar extra.</summary>
public sealed class Tray : IDisposable
{
    private readonly TaskbarIcon _icon;

    public Tray(Action open, Action resume, Action startFocus, Action quit)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(new MenuFlyoutItem { Text = "Open PodTrackio", Command = new RelayCommand(open) });
        menu.Items.Add(new MenuFlyoutItem { Text = "Resume learning", Command = new RelayCommand(resume) });
        menu.Items.Add(new MenuFlyoutItem { Text = "Start a focus session", Command = new RelayCommand(startFocus) });
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new MenuFlyoutItem { Text = "Quit PodTrackio", Command = new RelayCommand(quit) });
        _icon = new TaskbarIcon
        {
            ToolTipText = "PodTrackio",
            IconSource = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "PodTrackio.ico"))),
            ContextMenuMode = ContextMenuMode.PopupMenu,
            ContextFlyout = menu,
            LeftClickCommand = new RelayCommand(open),
            NoLeftClickDelay = true,
        };
        _icon.ForceCreate();
    }

    public void SetStatus(string text) => _icon.ToolTipText = text;

    public void Dispose() => _icon.Dispose();
}
