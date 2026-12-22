using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Vintner.Core;
using Vintner.Core.Diagnostics;
using Vintner.Core.Localization;
using Vintner.Core.Metadata;
using Vintner.Core.Platform;
using Vintner.Core.Settings;
using Vintner.Core.Steam;
using Vintner.Core.Tasks;
using Vintner.Core.Tracking;
using Vintner.Infrastructure;
using Vintner.Localization;
using Vintner.Logging;
using Vintner.Platform.Linux;
using Vintner.Platform.Windows;
using Vintner.Services;
using Vintner.ViewModels;
using Vintner.ViewModels.Library;
using Vintner.ViewModels.Pages;
using Vintner.ViewModels.Runtime;
using Vintner.ViewModels.Tasks;

namespace Vintner.Bootstrap;

/// <summary>Composition root: logging, DI registrations and platform selection.</summary>
internal static class AppHost
{
    public static AppPaths ResolvePaths()
    {
        if (OperatingSystem.IsLinux())
        {
            return XdgAppPaths.Resolve();
        }

        if (OperatingSystem.IsWindows())
        {
            return WindowsAppPaths.Resolve();
        }

        throw new PlatformNotSupportedException("Vintner supports Linux and Windows only.");
    }

    /// <summary>The application log; null until <see cref="ConfigureLogging"/> ran (tests).</summary>
    public static LogHub? Logs { get; private set; }

    /// <summary>What Serilog hands to <see cref="Logs"/> at all: Debug (for error context) or lower if a tag asks for it.</summary>
    private static readonly LoggingLevelSwitch Capture = new(LogEventLevel.Debug);

    /// <summary>
    /// <c>VINTNER_LOG="Launching:V *:D"</c> (logcat syntax) overrides the settings, e.g. for problems at
    /// startup; the older <c>VINTNER_LOG_LEVEL=debug</c> still means <c>*:D</c>.
    /// </summary>
    private static string? EnvironmentSpec =>
        Environment.GetEnvironmentVariable("VINTNER_LOG")
        ?? (Environment.GetEnvironmentVariable("VINTNER_LOG_LEVEL") is { } level
            && (level.Equals("debug", StringComparison.OrdinalIgnoreCase) || level.Equals("verbose", StringComparison.OrdinalIgnoreCase))
                ? "*:D"
                : null);

    /// <summary>
    /// Daily application log, kept for 14 days, with credentials masked (docs/02-architecture.md §6.2).
    /// </summary>
    public static void ConfigureLogging(IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        Logs = new LogHub(paths.LogsDirectory);
        ApplyFilter(LogFilter.Parse(LogPriority.Info, EnvironmentSpec));
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.ControlledBy(Capture)
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("System.Net.Http.HttpClient", LogEventLevel.Warning)
            .WriteTo.Sink(Logs)
            .CreateLogger();
    }

    /// <summary>The filter from the settings ("verbose logging", per-tag levels) and the environment.</summary>
    public static LogFilter FilterFor(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return LogFilter.Parse(
            settings.Diagnostics.VerboseLogging ? LogPriority.Debug : LogPriority.Info,
            settings.Diagnostics.LogTags,
            EnvironmentSpec);
    }

    public static void ApplyLogLevel(AppSettings settings) => ApplyFilter(FilterFor(settings));

    private static void ApplyFilter(LogFilter filter)
    {
        if (Logs is not null)
        {
            Logs.Filter = filter;
        }

        Capture.MinimumLevel = LogHub.Level((LogPriority)Math.Min((int)filter.Lowest, (int)LogPriority.Debug));
    }

    /// <param name="configure">Extra registrations applied last (tests replace services here).</param>
    public static IHost Build(IAppPaths paths, string[] args, Action<IServiceCollection>? configure = null)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
            DisableDefaults = true,
        });

        builder.Services.AddSerilog();
        builder.Services.AddSingleton(paths);
        builder.Services.AddVintnerCore();
        builder.Services.AddVintnerInfrastructure();
        AddPlatform(builder.Services);
        AddUi(builder.Services);
        configure?.Invoke(builder.Services);

        return builder.Build();
    }

    /// <summary>
    /// Loads user credentials (moving a GitHub token from the old settings field), keeps the
    /// metadata language in sync with the UI and starts automatic metadata lookups.
    /// </summary>
    public static async Task StartMetadataAsync(IServiceProvider services)
    {
        var credentials = services.GetRequiredService<ICredentialStore>();
        await credentials.LoadAsync().ConfigureAwait(false);
        foreach (var name in CredentialNames.All)
        {
            Vintner.Core.Diagnostics.SecretRedactor.Register(credentials.GetValue(name));
        }

        var settings = services.GetRequiredService<ISettingsService>();
        if (settings.Current.Network.GitHubToken is { Length: > 0 } token)
        {
            await credentials.SetAsync(CredentialNames.GitHubToken, token).ConfigureAwait(false);
            await settings.UpdateAsync(s => s with { Network = s.Network with { GitHubToken = null } }).ConfigureAwait(false);
        }

        var options = services.GetRequiredService<MetadataOptions>();
        options.Language = Localizer.Instance.Culture.Name;
        Localizer.Instance.CultureChanged += (_, _) => options.Language = Localizer.Instance.Culture.Name;
        services.GetRequiredService<MetadataService>().AttachToLibrary();
        services.GetService<Vintner.Core.Prefixes.GalgameAutoSetup>()?.Attach();
        services.GetRequiredService<Vintner.Core.Saves.SaveBackupService>().Attach();
    }

    /// <summary>
    /// Keeps Steam play time current after Steam games launched from Vintner, and re-scans
    /// Steam in the background when enabled (docs/modules/07-steam.md §3.3).
    /// </summary>
    public static void StartSteam(IServiceProvider services)
    {
        var steam = services.GetRequiredService<SteamService>();
        steam.AttachTo(services.GetRequiredService<GameSessionService>());
        if (services.GetRequiredService<ISettingsService>().Current.Steam.SyncOnStartup)
        {
            services.GetRequiredService<ITaskQueue>().Enqueue(new BackgroundTaskRequest
            {
                Title = LocalizableText.Of("Task.SteamSync"),
                Locks = ["steam"],
                Work = ctx => steam.SyncAsync(ctx.CancellationToken),
            });
        }
    }

    private static void AddPlatform(IServiceCollection services)
    {
        if (OperatingSystem.IsLinux())
        {
            services.AddVintnerLinux();
        }
        else if (OperatingSystem.IsWindows())
        {
            services.AddVintnerWindows();
        }
    }

    private static void AddUi(IServiceCollection services)
    {
        services.AddSingleton<AppearanceService>();
        services.AddSingleton<Services.Shell.ToastManager>();
        services.AddSingleton<Services.Shell.DialogManager>();
        services.AddSingleton(sp =>
        {
            var shell = ActivatorUtilities.CreateInstance<UiShell>(sp);
            shell.AttachAsErrorReporter();
            return shell;
        });
        services.AddSingleton<ImageLoader>();
        services.AddSingleton<GameActions>();
        services.AddSingleton<InstallFlow>();

        services.AddSingleton<TaskPanelViewModel>();
        services.AddSingleton<LibraryPageViewModel>();
        services.AddSingleton<StatsPageViewModel>();
        services.AddSingleton<OnboardingViewModel>();
        services.AddSingleton<AppCommandHandler>();
        services.AddSingleton<BackgroundMode>();
        services.AddSingleton<TrayService>();
        services.AddSingleton<SteamPageViewModel>();
        services.AddSingleton<SettingsPageViewModel>();
        if (OperatingSystem.IsLinux())
        {
            services.AddSingleton<RuntimePageViewModel>();
        }

        services.AddSingleton<MainWindowViewModel>();
    }
}
