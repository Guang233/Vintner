using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Events;
using SukiUI.Dialogs;
using SukiUI.Toasts;
using Vintner.Core;
using Vintner.Core.Platform;
using Vintner.Infrastructure;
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
        services.AddSingleton<GameActions>();

        services.AddSingleton<TaskPanelViewModel>();
        services.AddSingleton<LibraryPageViewModel>();
        services.AddSingleton<StatsPageViewModel>();
        services.AddSingleton<SteamPageViewModel>();
        services.AddSingleton<SettingsPageViewModel>();
        if (OperatingSystem.IsLinux())
        {
            services.AddSingleton<RuntimePageViewModel>();
        }

        services.AddSingleton<MainWindowViewModel>();
    }
}
