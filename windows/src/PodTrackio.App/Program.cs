using System.IO.Pipes;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace PodTrackio.App;

/// <summary>
/// Custom entry point: one running PodTrackio. A second launch (for example the browser opening
/// podtrackio://auth-callback) hands its arguments to the first instance over a named pipe and exits.
/// </summary>
public static class Program
{
    private const string MutexName = "Local\\PodTrackio.SingleInstance";
    internal const string PipeName = "PodTrackio.Activation";

    [STAThread]
    private static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Crash(e.ExceptionObject as Exception);
        try { return Run(args); }
        catch (Exception e) { Crash(e); return 1; }
    }

    internal static readonly string CrashLog = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PodTrackio", "crash.log");

    /// Writes the error to %LOCALAPPDATA%\PodTrackio\crash.log and shows it, so a failed start is never silent.
    internal static void Crash(Exception? e)
    {
        var text = $"{DateTime.Now:u} PodTrackio {typeof(Program).Assembly.GetName().Version}\n{e}\n\n";
        try { Directory.CreateDirectory(Path.GetDirectoryName(CrashLog)!); File.AppendAllText(CrashLog, text); } catch { }
        Console.Error.WriteLine(text);
        if (Environment.GetEnvironmentVariable("PODTRACKIO_SMOKE") == null)
            MessageBoxW(IntPtr.Zero, $"PodTrackio couldn't start.\n\n{e?.Message}\n\nDetails were saved to:\n{CrashLog}", "PodTrackio", 0x10);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    private static int Run(string[] args)
    {
        using var mutex = new Mutex(true, MutexName, out var first);
        if (!first)
        {
            Forward(args);
            return 0;
        }
        // WebView2 keeps its profile beside the cache, not beside the (possibly read-only) exe.
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PodTrackio", "WebView2"));
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_p =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App(args);
        });
        GC.KeepAlive(mutex);
        return 0;
    }

    private static void Forward(string[] args)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            pipe.Connect(3000);
            using var writer = new StreamWriter(pipe);
            writer.WriteLine(args.Length > 0 ? args[0] : "--activate");
        }
        catch (Exception e) when (e is IOException or TimeoutException) { }
    }

    /// Listens for activations forwarded by later launches.
    internal static void Listen(Action<string> onMessage, CancellationToken ct)
    {
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync(ct);
                    using var reader = new StreamReader(pipe);
                    if (await reader.ReadLineAsync(ct) is { } line) onMessage(line);
                }
                catch (OperationCanceledException) { return; }
                catch (IOException) { await Task.Delay(500, ct); }
            }
        }, ct);
    }
}
