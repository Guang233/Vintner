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
        services.AddSingleton<Core.Metadata.ICredentialStore, Security.SecretServiceCredentialStore>();

        // Runners and prefixes (docs/modules/02-runners.md, 03-prefix.md) exist only on Linux.
        services.AddSingleton(sp => RunnerPaths.ForLinux(sp.GetRequiredService<IAppPaths>()));
        services.AddSingleton<RunnerService>();
        services.AddSingleton<RunnerInstaller>();
        services.AddSingleton<PrefixService>();
        services.AddSingleton<ILaunchContextProvider>(sp => sp.GetRequiredService<PrefixService>());

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        services.AddSingleton(new Core.Steam.SteamEnvironment(
            [.. Core.Steam.SteamLocator.LinuxRootCandidates(home)],
            IsWindows: false,
            name => Core.Processes.ExecutableLocator.FindInPath(name)));
        return services;
    }
}
