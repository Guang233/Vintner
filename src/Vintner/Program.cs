using Avalonia;
using Avalonia.Media;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Vintner.Bootstrap;
using Vintner.Core.Localization;
using Vintner.Core.Platform;
using Vintner.Core.Settings;
using Vintner.Core.Tracking;
using Vintner.Infrastructure.Persistence;
using Vintner.Localization;
using Vintner.Logging;
using Vintner.Services;

namespace Vintner;

internal static class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static int Main(string[] args)
    {
        LauncherCommand.DetectAppImage();

        // Tells the Windows installer that Vintner is running (packaging/windows/vintner.iss).
        using var running = OperatingSystem.IsWindows() ? new Mutex(false, "Vintner.Running") : null;

        // Capture OS language preferences before anything changes the process culture.
        _ = SystemLanguages.Preferences;

        IAppPaths paths = AppHost.ResolvePaths();
        paths.EnsureCreated();
        AppHost.ConfigureLogging(paths);

        // Single instance (docs/modules/01-library.md §5.1): hand the command line to a running Vintner.
        var command = AppCommand.Parse(args);
        var channel = AppCommand.ChannelName(paths);
        if (SingleInstance.TryForward(channel, command, TimeSpan.FromMilliseconds(400)))
        {
            Log.Information("Forwarded {Command} to the running instance", command);
            Log.CloseAndFlush();
            return 0;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var exception = e.ExceptionObject as Exception ?? new InvalidOperationException(e.ExceptionObject?.ToString());
            Log.Fatal(exception, "Unhandled exception (terminating: {Terminating})", e.IsTerminating);
            Crash(paths, exception, e.IsTerminating ? "unhandled exception, process terminating" : "unhandled exception");
            Log.CloseAndFlush();
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
            Log.Error(e.Exception, "Unobserved exception of a background task");

        try
        {
            var marker = new CrashMarker(paths);
            var previousStart = marker.Begin();
            App.PreviousRunCrashed = previousStart is not null;
            App.PreviousCrashReport = previousStart is { } since ? CrashReports.Since(paths, since)?.FullName : null;
            Log.Information("Starting {Summary}", Vintner.Core.Diagnostics.SystemInfo.Summary());
            if (previousStart is not null)
            {
                Log.Warning("The previous run (started {Start:yyyy-MM-dd HH:mm:ss} UTC) did not exit cleanly; crash report: {Report}",
                    previousStart, App.PreviousCrashReport ?? "none (killed or power loss)");
            }

            Log.Debug("Paths: data {Data}, config {Config}, cache {Cache}, logs {Logs}",
                paths.DataDirectory, paths.ConfigDirectory, paths.CacheDirectory, paths.LogsDirectory);
            var host = AppHost.Build(paths, args);

            // Blocking waits are intentional: the main thread must stay the STA UI thread.
            var settings = host.Services.GetRequiredService<ISettingsService>();
            settings.LoadAsync().GetAwaiter().GetResult();
            AppHost.ApplyLogLevel(settings.Current);
            settings.Changed += (_, s) => AppHost.ApplyLogLevel(s);
            host.Services.GetRequiredService<DatabaseInitializer>().InitializeAsync().GetAwaiter().GetResult();
            host.StartAsync().GetAwaiter().GetResult();

            // Close or re-attach sessions left running by a previous instance (FR-PT-02).
            host.Services.GetRequiredService<GameSessionService>().RecoverAsync().GetAwaiter().GetResult();

            var language = UiLanguage.ResolveSetting(settings.Current.Language, () => SystemLanguages.Preferences);
            Localizer.Instance.SetCulture(language);
            AppHost.StartMetadataAsync(host.Services).GetAwaiter().GetResult();
            AppHost.StartSteam(host.Services);
            host.Services.GetService<Vintner.Core.Runners.RunnerUpdateService>()?.Start();
            StartTray(host.Services.GetRequiredService<ITrayHost>());

            App.Services = host.Services;
            App.StartupCommand = command;
            using var instance = new SingleInstance(channel, c => host.Services.GetRequiredService<AppCommandHandler>().HandleAsync(c));
            instance.Start();
            var exitCode = BuildAvaloniaApp(language).StartWithClassicDesktopLifetime(args);

            // Before the services go away: games still running get their progress saved, to be
            // re-attached on the next start (saving needs the database the container owns).
            host.Services.GetRequiredService<GameSessionService>().StopTrackingAsync().GetAwaiter().GetResult();
            host.StopAsync().GetAwaiter().GetResult();

            ((IAsyncDisposable)host).DisposeAsync().AsTask().GetAwaiter().GetResult();
            marker.End();
            Log.Information("Vintner exited ({ExitCode})", exitCode);
            return exitCode;
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Vintner terminated unexpectedly");
            Crash(paths, ex, "startup or shutdown");
            return 1;
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    // Whether the desktop has a tray decides whether "--minimized" starts to the tray, so it is
    // known before the window opens; a slow bus only delays that answer, never the start.
    private static void StartTray(ITrayHost tray)
    {
        try
        {
            tray.StartAsync().WaitAsync(TimeSpan.FromSeconds(1)).GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
            Log.Warning("The tray did not answer within a second; starting as if there were none");
        }
    }

    /// <summary>Writes a crash report with the recent log (docs/02-architecture.md §6.2).</summary>
    internal static void Crash(IAppPaths paths, Exception exception, string origin)
    {
        var report = CrashReports.Write(paths, exception, origin, AppHost.Logs?.Recent() ?? []);
        if (report is not null)
        {
            Log.Information("Crash report written to {Path}", report);
        }
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp() => BuildAvaloniaApp(UiLanguage.Fallback);

    private static AppBuilder BuildAvaloniaApp(string language)
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .With(new FontManagerOptions
            {
                // The asset path rather than the "fonts:Inter" collection key: lookups through the
                // registered collection intermittently failed to find it ("Could not create glyphTypeface").
                DefaultFamilyName = UiFonts.Inter,
                FontFallbacks = UiFonts.CreateFallbacks(language),
            })
            // Popups (flyouts, menus, dropdowns, tooltips) are drawn inside the window rather than
            // as windows of their own. A popup window kept the size it opened at: clearing the
            // task panel or expanding a task's log cut its content off at the bottom. In-window
            // popups follow their content, draw their shadows and rounded corners without relying
            // on the compositor, and are what the headless UI tests render.
            // Avalonia keeps 28 MB of textures on the GPU. One layer of a maximized 2560x1440 window
            // takes 14 MB, so covers were thrown out and uploaded again every frame, which took
            // the render thread 19 ms a frame while a game's page opened.
            .With(new SkiaOptions { MaxGpuResourceSizeBytes = 256 * 1024 * 1024 })
            .With(new X11PlatformOptions { OverlayPopups = true })
            .With(new Win32PlatformOptions { OverlayPopups = true })
            .LogToTrace();
}
