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

    public static void ConfigureLogging(IAppPaths paths)
    {
        Log.Logger = new LoggerConfiguration()
#if DEBUG
            .MinimumLevel.Debug()
#else
            .MinimumLevel.Information()
#endif
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
            .Enrich.FromLogContext()
            .WriteTo.File(
                Path.Combine(paths.LogsDirectory, "vintner-.log"),
                rollingInterval: RollingInterval.Day,
                formatProvider: System.Globalization.CultureInfo.InvariantCulture,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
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
        services.AddSingleton<UiShell>();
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
