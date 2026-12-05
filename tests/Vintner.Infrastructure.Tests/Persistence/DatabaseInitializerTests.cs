using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vintner.Core.Platform;
using Vintner.Infrastructure.Persistence;

namespace Vintner.Infrastructure.Tests.Persistence;

public sealed class DatabaseInitializerTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    private ServiceProvider BuildServices()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(_temp.Paths);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddVintnerInfrastructure();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Creates_database_with_migrations_applied_and_wal_enabled()
    {
        await using var services = BuildServices();

        await services.GetRequiredService<DatabaseInitializer>().InitializeAsync(TestContext.Current.CancellationToken);

        Assert.True(File.Exists(_temp.Paths.DatabasePath));
        await using var context = await services.GetRequiredService<IDbContextFactory<VintnerDbContext>>()
            .CreateDbContextAsync(TestContext.Current.CancellationToken);
        Assert.Empty(await context.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken));

        var connection = context.Database.GetDbConnection();
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";
        var mode = (string?)await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
        Assert.Equal("wal", mode);
    }

    [Fact]
    public async Task Initialization_is_idempotent_and_skips_backup_without_pending_migrations()
    {
        await using var services = BuildServices();
        var initializer = services.GetRequiredService<DatabaseInitializer>();

        await initializer.InitializeAsync(TestContext.Current.CancellationToken);
        await initializer.InitializeAsync(TestContext.Current.CancellationToken);

        Assert.False(Directory.Exists(initializer.BackupDirectory));
    }
}
