using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Tracking;
using Vintner.Platform.Linux.Processes;

namespace Vintner.Platform.Linux;

public static class LinuxServiceCollectionExtensions
{
    [SupportedOSPlatform("linux")]
    public static IServiceCollection AddVintnerLinux(this IServiceCollection services)
    {
        services.AddSingleton<IGameProcessHost, LinuxGameProcessHost>();
        return services;
    }
}
