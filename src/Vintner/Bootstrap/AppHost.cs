using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Events;
using SukiUI.Dialogs;
using SukiUI.Toasts;
using Vintner.Core;
using Vintner.Core.Localization;
using Vintner.Core.Metadata;
using Vintner.Core.Platform;
using Vintner.Core.Settings;
using Vintner.Core.Steam;
using Vintner.Core.Tasks;
using Vintner.Core.Tracking;
using Vintner.Infrastructure;
using Vintner.Localization;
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

    /// <summary>Application log level, changed at runtime by the "verbose logging" setting.</summary>
    public static Serilog.Core.LoggingLevelSwitch LogLevel { get; } = new(LogEventLevel.Information);

    /// <summary><c>VINTNER_LOG_LEVEL=debug</c> forces verbose logging (e.g. for problems at startup).</summary>
    private static bool VerboseFromEnvironment =>
        Environment.GetEnvironmentVariable("VINTNER_LOG_LEVEL") is { } level
        && (level.Equals("debug", StringComparison.OrdinalIgnoreCase) || level.Equals("verbose", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Daily application log, kept for 14 days, with credentials masked (docs/02-architecture.md §6.2).
    /// </summary>
    public static void ConfigureLogging(IAppPaths paths)
    {
        LogLevel.MinimumLevel = DebugBuild || VerboseFromEnvironment ? LogEventLevel.Debug : LogEventLevel.Information;
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.ControlledBy(LogLevel)
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
            .MinimumLevel.Override("System.Net.Http.HttpClient", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.File(
                new RedactingFormatter("{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}"),
                Path.Combine(paths.LogsDirectory, "vintner-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14)
            .CreateLogger();
    }

    public static void ApplyLogLevel(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        LogLevel.MinimumLevel = settings.Diagnostics.VerboseLogging || VerboseFromEnvironment || DebugBuild ? LogEventLevel.Debug : LogEventLevel.Information;
    }

    /// <summary>Development builds always log verbosely.</summary>
    private static bool DebugBuild =>
#if DEBUG
        true;
#else
        false;
#endif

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
        services.AddSingleton<ISukiToastManager, SukiToastManager>();
        services.AddSingleton<ISukiDialogManager, SukiDialogManager>();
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
        services.AddSingleton<SteamPageViewModel>();
        services.AddSingleton<SettingsPageViewModel>();
        if (OperatingSystem.IsLinux())
        {
            services.AddSingleton<RuntimePageViewModel>();
        }

        services.AddSingleton<MainWindowViewModel>();
    }
}
