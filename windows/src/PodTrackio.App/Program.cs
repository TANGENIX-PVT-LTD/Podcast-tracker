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
