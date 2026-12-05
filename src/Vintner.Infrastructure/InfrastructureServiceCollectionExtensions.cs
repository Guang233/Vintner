using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Library;
using Vintner.Core.Net;
using Vintner.Core.Platform;
using Vintner.Core.Prefixes;
using Vintner.Core.Processes;
using Vintner.Core.Settings;
using Vintner.Infrastructure.Library;
using Vintner.Infrastructure.Net;
using Vintner.Infrastructure.Persistence;
using Vintner.Infrastructure.Processes;
using Vintner.Infrastructure.Settings;

namespace Vintner.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddVintnerInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<JsonSettingsService>();
        services.AddSingleton<ISettingsService>(sp => sp.GetRequiredService<JsonSettingsService>());

        services.AddDbContextFactory<VintnerDbContext>((sp, options) =>
        {
            var paths = sp.GetRequiredService<IAppPaths>();
            options.UseSqlite($"Data Source={paths.DatabasePath}");
        });
        services.AddSingleton<DatabaseInitializer>();
        services.AddSingleton<IGameRepository, GameRepository>();
        services.AddSingleton<IPlaySessionRepository, PlaySessionRepository>();
        services.AddSingleton<IPrefixRepository, PrefixRepository>();

        services.AddSingleton<VintnerHttp>();
        services.AddSingleton<IReleaseClient, GitHubReleaseClient>();
        services.AddSingleton<IFileDownloader, HttpFileDownloader>();
        services.AddSingleton<IArchiveExtractor, ArchiveExtractor>();
        services.AddSingleton<IProcessRunner, ProcessRunner>();

        return services;
    }
}
