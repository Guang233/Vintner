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
            Log.Fatal(e.ExceptionObject as Exception, "Unhandled exception");
        TaskScheduler.UnobservedTaskException += (_, e) =>
            Log.Error(e.Exception, "Unobserved task exception");

        try
        {
            var marker = new CrashMarker(paths);
            App.PreviousRunCrashed = marker.Begin();
            Log.Information("Starting Vintner{Crashed}{NewLine}{Environment}",
                App.PreviousRunCrashed ? " (the previous run did not exit cleanly)" : string.Empty,
                Environment.NewLine,
                Vintner.Core.Diagnostics.SystemInfo.Format(paths));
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

            App.Services = host.Services;
            App.StartupCommand = command;
            using var instance = new SingleInstance(channel, c => host.Services.GetRequiredService<AppCommandHandler>().HandleAsync(c));
            instance.Start();
            var exitCode = BuildAvaloniaApp(language).StartWithClassicDesktopLifetime(args);

            host.StopAsync().GetAwaiter().GetResult();

            // Async disposal: GameSessionService persists running sessions for re-attach.
            ((IAsyncDisposable)host).DisposeAsync().AsTask().GetAwaiter().GetResult();
            marker.End();
            Log.Information("Vintner exited ({ExitCode})", exitCode);
            return exitCode;
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Vintner terminated unexpectedly");
            return 1;
        }
        finally
        {
            Log.CloseAndFlush();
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
                DefaultFamilyName = "fonts:Inter#Inter",
                FontFallbacks = UiFonts.CreateFallbacks(language),
            })
            .LogToTrace();
}
