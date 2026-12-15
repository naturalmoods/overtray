using Microsoft.Extensions.Logging;
using Overtray.App.Logging;
using Overtray.App.Tray;
using Overtray.App.Web;
using Overtray.App.Windows;
using Overtray.Core.Events;
using Overtray.Core.Pairing;

namespace Overtray.App;

internal static class Program
{
    private const string MutexName = @"Local\Overtray.App";

    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out bool isFirst);
        if (!isFirst)
            return;

        ApplicationConfiguration.Initialize();

        using var logFile = new FileLoggerProvider(AppPaths.Logs);
        using ILoggerFactory logs = LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            // ASP.NET Core logs every request at Information; that would flood the file log.
            builder.AddFilter("Microsoft", LogLevel.Warning);
            builder.AddFilter("System", LogLevel.Warning);
            builder.AddProvider(logFile);
        });

        ILogger log = logs.CreateLogger("Overtray.Program");
        Application.ThreadException += (_, e) => LogUnhandled(log, "UI", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogUnhandled(log, "process", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogUnhandled(log, "task", e.Exception);
            e.SetObserved();
        };

        var queue = new EventQueue();
        var codes = new PairingCodes();
        var sessions = new SessionStore(new DpapiSessionFile(
            Path.Combine(AppPaths.LocalState, "sessions.bin"),
            logs.CreateLogger<DpapiSessionFile>()));
        var icons = new AppIcons();
        using var watcher = new NotificationWatcher(queue, icons, logs.CreateLogger<NotificationWatcher>());
        using var audio = new AudioOutputService(queue, logs.CreateLogger<AudioOutputService>());
        using var connections = new SseConnections(sessions);
        using var updates = new UpdateCheck(logs.CreateLogger<UpdateCheck>());
        WebHost host = new(queue, codes, sessions, audio, connections, icons, watcher, logs);

        // Audio enumeration can be slow; the window and the phone page must not wait for it.
        _ = Task.Run(() =>
        {
            try
            {
                audio.Start();
            }
            catch (Exception ex)
            {
                log.LogError("Audio start failed: {Type}: {Message}", ex.GetType().Name, ex.Message);
            }
        });

        watcher.Start();
        updates.Start();

        bool started = false;
        try
        {
            started = StartWebHost(host, log);
            if (started)
            {
                using var tray = new TrayController(codes, sessions, watcher, connections, updates);
                using var display = new DisplayPower();
                Application.Run(tray);
            }
        }
        finally
        {
            if (started)
                host.StopAsync().GetAwaiter().GetResult();

            host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static bool StartWebHost(WebHost host, ILogger log)
    {
        try
        {
            host.StartAsync().GetAwaiter().GetResult();
            log.LogInformation("Web host listening on http://127.0.0.1:{Port}/", WebHost.Port);
            return true;
        }
        catch (IOException ex)
        {
            // Kestrel reports "port already in use" as an IOException.
            log.LogError("Web host did not start: {Type}: {Message}", ex.GetType().Name, ex.Message);
            MessageBox.Show(
                $"Port {WebHost.Port} is already in use. Close the other program using it and start Overtray again.",
                "Overtray",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return false;
        }
    }

    private static void LogUnhandled(ILogger log, string source, Exception? exception) =>
        log.LogError(
            "Unhandled exception ({Source}): {Type}: {Message}",
            source,
            exception?.GetType().Name ?? "unknown",
            exception?.Message);
}
