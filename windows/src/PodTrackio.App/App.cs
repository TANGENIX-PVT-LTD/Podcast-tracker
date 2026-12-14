using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;
using PodTrackio.App.Platform;
using PodTrackio.App.Ui;
using PodTrackio.Core;
using PodTrackio.Core.Models;
using PodTrackio.Core.Services;

namespace PodTrackio.App;

/// <summary>
/// The WinUI application. App.xaml only merges the Fluent theme resources; its presence also makes
/// the build generate resources.pri, without which WinUI cannot find its themes and no window opens.
/// </summary>
public sealed partial class App : Application
{
    private readonly string[] _args;
    private readonly CancellationTokenSource _shutdown = new();
    private DispatcherQueueTimer? _minuteTimer, _syncTimer;
    private Guid? _lastUser;
    private bool _quitting;

    public static new App Current => (App)Application.Current;
    public AppConfig Config { get; } = Preview.Folder is null ? AppConfig.Load() : Preview.Config();
    public AppState State { get; private set; } = null!;
    public BrainService Brain { get; private set; } = null!;
    public MainWindow Window { get; private set; } = null!;
    public DispatcherQueue Dispatcher { get; private set; } = null!;
    public LoopbackCallbackServer Loopback { get; } = new();
    private Tray? _tray;
    private ReminderScheduler? _reminders;

    public App(string[] args)
    {
        _args = args;
        InitializeComponent();
        UnhandledException += (_, e) => { Debug.WriteLine(e.Exception); try { Directory.CreateDirectory(Path.GetDirectoryName(Program.CrashLog)!); File.AppendAllText(Program.CrashLog, $"{DateTime.Now:u} UI error\n{e.Exception}\n\n"); } catch { } e.Handled = true; };
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        Dispatcher = DispatcherQueue.GetForCurrentThread();

        var preview = Preview.Folder is not null;
        ISecretStore secrets = preview ? new MemorySecretStore() : new CredentialStore();
        var store = preview ? Preview.Store() : new LocalStore();
        var auth = new AuthService(Config, secrets);
        var cloud = new SupabaseClient(Config, auth);
        var tools = new MediaTools(Path.Combine(AppContext.BaseDirectory, "Tools", "yt-dlp.exe"), null);
        State = new AppState(store, auth, cloud, new MediaStore(store, tools), new PlaylistImporter(tools), secrets);
        Brain = new BrainService(store, secrets);
        _reminders = new ReminderScheduler(State);

        if (preview)
        {
            // Screenshot mode: no protocol, toasts, tray, timers or network; render each screen and exit.
            State.Load();
            AppTheme.Find(State.Preferences.Theme).ApplyAccent(Resources);
            Window = new MainWindow(this);
            Window.ShowAndActivate();
            try { await Preview.Run(this); }
            catch (Exception e) { Program.Crash(e); }
            _quitting = true;
            Window.Close();
            Exit();
            return;
        }

        Shell.RegisterProtocol();
        Toasts.Register(argument => Run(() => { Window.ShowAndActivate(); if (argument.Contains("resume")) ResumeLearning(); }));
        Program.Listen(message => Run(() => HandleActivation(message)), _shutdown.Token);
        Loopback.CallbackReceived += callback => Run(async () => { await State.Auth.HandleCallback(callback); Loopback.Stop(); });

        await auth.RestoreSession();
        _lastUser = auth.UserId;
        State.Load();
        State.Moment += (title, body) => Toasts.Show(title, body);
        auth.Changed += () => Run(OnAuthChanged);

        AppTheme.Find(State.Preferences.Theme).ApplyAccent(Resources);
        Window = new MainWindow(this);
        Window.Closing += cancel =>
        {
            if (_quitting) return;
            cancel();
            Window.Hide();
        };
        _tray = new Tray(() => Run(Window.ShowAndActivate), () => Run(ResumeLearning), () => Run(StartFocusSession), () => Run(Quit));

        var background = _args.Contains("--background");
        var protocol = _args.FirstOrDefault(a => a.StartsWith("podtrackio:", StringComparison.OrdinalIgnoreCase));
        if (!background) Window.ShowAndActivate();
        if (protocol is not null) HandleActivation(protocol);

        _minuteTimer = Dispatcher.CreateTimer();
        _minuteTimer.Interval = TimeSpan.FromMinutes(1);
        _minuteTimer.Tick += async (_, _) =>
        {
            _reminders.Tick(Clock.Now());
            State.Media.CleanupExpired(Clock.Now());
            await State.RefreshTeam();
            UpdateTray();
        };
        _minuteTimer.Start();
        _syncTimer = Dispatcher.CreateTimer();
        _syncTimer.Interval = TimeSpan.FromMinutes(5);
        _syncTimer.Tick += async (_, _) => await State.RefreshCloudData();
        _syncTimer.Start();
        State.Changed += UpdateTray;
        await State.RefreshCloudData();
    }

    public void Run(Action action) => Dispatcher.TryEnqueue(() => action());
    public void Run(Func<Task> action) => Dispatcher.TryEnqueue(async () => await action());

    private void HandleActivation(string message)
    {
        Window.ShowAndActivate();
        if (message.StartsWith("podtrackio:", StringComparison.OrdinalIgnoreCase))
            _ = State.Auth.HandleCallback(message).ContinueWith(_ => Run(Loopback.Stop));
    }

    private async void OnAuthChanged()
    {
        if (State.Auth.UserId != _lastUser)
        {
            _lastUser = State.Auth.UserId;
            State.AccountChanged();
            if (State.Auth.IsAuthenticated) await State.RefreshCloudData();
        }
        Window.Render();
    }

    public void BeginSignIn(string provider)
    {
        Loopback.Start();
        Shell.Open(State.Auth.BeginOAuth(provider).ToString());
    }

    public void ResumeLearning()
    {
        Window.ShowAndActivate();
        if (State.NextPodcast is { } next) Window.OpenPlayer(next);
    }

    public void StartFocusSession()
    {
        Window.ShowAndActivate();
        if (State.NextPodcast is not { } next) { Window.Navigate("library"); return; }
        State.PrepareCommitment(next, State.Preferences.FocusMinutes, "focus");
        Window.OpenPlayer(next);
    }

    private void UpdateTray()
    {
        if (_tray is null) return;
        var status = State.IsTracking && State.SelectedPodcast is { } p
            ? $"PodTrackio · learning {U.Clock(State.CurrentSessionSeconds)} · {p.Title}"
            : $"PodTrackio · {State.TodayWatchedMinutes} min today · {State.StreakStatus.Count}-day streak";
        _tray.SetStatus(status.Length > 120 ? status[..120] : status);
    }

    public void ApplyTheme(string id)
    {
        State.SavePreferences(p => p.Theme = id);
        AppTheme.Find(id).ApplyAccent(Resources);
        Window.ApplyTheme();
    }

    public void Quit()
    {
        _quitting = true;
        if (State.IsTracking) State.StopTracking();
        State.SaveLocal();
        Brain.Save();
        _shutdown.Cancel();
        Loopback.Dispose();
        _tray?.Dispose();
        Toasts.Unregister();
        Window.Close();
        Exit();
    }
}
