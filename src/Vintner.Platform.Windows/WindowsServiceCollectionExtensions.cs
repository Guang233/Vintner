using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Tracking;
using Vintner.Platform.Windows.Processes;

namespace Vintner.Platform.Windows;

public static class WindowsServiceCollectionExtensions
{
    [SupportedOSPlatform("windows")]
    public static IServiceCollection AddVintnerWindows(this IServiceCollection services)
    {
        services.AddSingleton<IGameProcessHost, WindowsGameProcessHost>();
        services.AddSingleton<Core.Metadata.ICredentialStore, Security.DpapiCredentialStore>();
        services.AddSingleton<Core.Installation.IInstallerHost, Installation.WindowsInstallerHost>();
        services.AddSingleton<Core.Platform.ITrayHost>(new Core.Platform.FixedTrayHost());
        services.AddSingleton<Core.Platform.IAutostart>(_ => new WindowsAutostart(Core.Platform.LauncherCommand.Current()));
        services.AddSingleton(new Core.Steam.SteamEnvironment(SteamRegistry.RootCandidates(), IsWindows: true, _ => null));
        return services;
    }
}
