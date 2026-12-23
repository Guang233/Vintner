using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Launching;
using Vintner.Core.Platform;
using Vintner.Core.Prefixes;
using Vintner.Core.Runners;
using Vintner.Core.Tracking;
using Vintner.Platform.Linux.Processes;

namespace Vintner.Platform.Linux;

public static class LinuxServiceCollectionExtensions
{
    [SupportedOSPlatform("linux")]
    public static IServiceCollection AddVintnerLinux(this IServiceCollection services)
    {
        services.AddSingleton<IGameProcessHost, LinuxGameProcessHost>();
        services.AddSingleton<Core.Platform.ISystemLocales, Locales.SystemLocales>();
        services.AddSingleton<Core.Metadata.ICredentialStore, Security.SecretServiceCredentialStore>();

        // Runners and prefixes (docs/modules/02-runners.md, 03-prefix.md) exist only on Linux.
        services.AddSingleton(sp => RunnerPaths.ForLinux(sp.GetRequiredService<IAppPaths>()));
        services.AddSingleton<RunnerService>();
        services.AddSingleton<RunnerInstaller>();
        services.AddSingleton<UmuSetup>();
        services.AddSingleton<PrefixService>();
        services.AddSingleton<Core.Storage.StorageService>();
        services.AddSingleton<RunnerUpdateService>();
        services.AddSingleton<RunnerRemovalService>();
        services.AddSingleton<PrefixTemplateService>();
        services.AddSingleton<ILaunchContextProvider>(sp => sp.GetRequiredService<PrefixService>());
        services.AddSingleton<Core.Saves.IPrefixRegistry>(sp => sp.GetRequiredService<PrefixService>());

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dataHome = XdgAppPaths.BaseDirectory(Environment.GetEnvironmentVariable("XDG_DATA_HOME"), home, ".local", "share");
        var configHome = XdgAppPaths.BaseDirectory(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"), home, ".config");
        services.AddSingleton<IAutostart>(_ => new XdgAutostart(configHome, LauncherCommand.Current()));
        services.AddSingleton<ITrayHost, StatusNotifierTray>();
        services.AddSingleton(new Core.Fonts.FontDirectories(
            ["/usr/share/fonts", "/usr/local/share/fonts", Path.Combine(dataHome, "fonts"), Path.Combine(home, ".fonts")]));
        services.AddSingleton<Core.Fonts.FontService>();
        services.AddSingleton<Core.Installation.IInstallerHost, PrefixInstallerHost>();
        services.AddSingleton<GalgameAutoSetup>();
        services.AddSingleton(new Core.Steam.SteamEnvironment(
            [.. Core.Steam.SteamLocator.LinuxRootCandidates(home)],
            IsWindows: false,
            name => Core.Processes.ExecutableLocator.FindInPath(name)));
        return services;
    }
}
