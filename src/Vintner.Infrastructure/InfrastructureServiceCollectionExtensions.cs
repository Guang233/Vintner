using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Library;
using Vintner.Core.Platform;
using Vintner.Core.Settings;
using Vintner.Infrastructure.Library;
using Vintner.Infrastructure.Persistence;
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

        return services;
    }
}
