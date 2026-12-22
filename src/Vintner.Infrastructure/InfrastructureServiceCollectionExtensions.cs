using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Vintner.Core.Library;
using Vintner.Core.Metadata;
using Vintner.Core.Net;
using Vintner.Core.Platform;
using Vintner.Core.Prefixes;
using Vintner.Core.Processes;
using Vintner.Core.Security;
using Vintner.Core.Settings;
using Vintner.Infrastructure.Library;
using Vintner.Infrastructure.Metadata;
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
        services.AddSingleton<ICollectionRepository, Library.CollectionRepository>();
        services.AddSingleton<ILibraryArchive, Library.LibraryArchiveService>();

        services.AddSingleton<VintnerHttp>();
        services.AddSingleton<IReleaseClient, GitHubReleaseClient>();
        services.AddSingleton<IFileDownloader, HttpFileDownloader>();
        services.AddSingleton<IArchiveExtractor, ArchiveExtractor>();
        services.AddSingleton<Core.Installation.IDiscImageService, Installation.DiscImageService>();
        services.AddSingleton<Core.Installation.IGameArchiveService, Installation.GameArchiveService>();
        services.AddSingleton<IProcessRunner, ProcessRunner>();

        // Metadata (docs/modules/06-metadata.md). Platforms may replace the credential store.
        services.AddSingleton<IMetadataLinkRepository, MetadataLinkRepository>();
        services.AddSingleton<Core.Steam.ISteamPlaytimeRepository, SteamPlaytimeRepository>();
        services.TryAddSingleton<ICredentialStore, FileCredentialStore>();
        services.AddSingleton<MetadataOptions>();
        services.AddSingleton<MetadataHttp>();
        services.AddSingleton<IMetadataProvider, VndbProvider>();
        services.AddSingleton<IMetadataProvider, BangumiProvider>();
        services.AddSingleton<IMetadataProvider, SteamStoreProvider>();
        services.AddSingleton<IArtworkProvider, SteamGridDbProvider>();

        return services;
    }
}
