using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Tasks;
using Vintner.Core.Tracking;

namespace Vintner.Core;

public static class CoreServiceCollectionExtensions
{
    public static IServiceCollection AddVintnerCore(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(new TaskQueueOptions());
        services.AddSingleton<TaskQueue>();
        services.AddSingleton<ITaskQueue>(sp => sp.GetRequiredService<TaskQueue>());

        services.TryAddSingleton(new TrackingOptions());
        services.AddSingleton<LaunchLogStore>();
        services.AddSingleton<LibraryService>();
        services.AddSingleton<Metadata.MetadataService>();
        services.AddSingleton<Steam.SteamService>();
        services.AddSingleton<ISteamLaunchProvider>(sp => sp.GetRequiredService<Steam.SteamService>());
        services.AddSingleton<GameSessionService>();
        services.AddSingleton<Saves.SaveBackupService>();
        services.AddSingleton<Installation.InstallerService>();
        services.AddSingleton<Steam.SteamShortcutImporter>();
        services.AddSingleton<Statistics.StatisticsService>();
        services.AddSingleton<CollectionService>();
        services.AddSingleton<Platform.DesktopShortcuts>();
        services.AddSingleton<Updates.UpdateService>();
        return services;
    }
}
