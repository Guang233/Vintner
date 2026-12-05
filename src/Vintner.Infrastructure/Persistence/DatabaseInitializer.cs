using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Vintner.Core.Platform;

namespace Vintner.Infrastructure.Persistence;

/// <summary>
/// Prepares the database at startup: backs it up when migrations are pending,
/// applies migrations and enables WAL (docs/03-data-model.md §6).
/// </summary>
public sealed partial class DatabaseInitializer(
    IDbContextFactory<VintnerDbContext> contextFactory,
    IAppPaths paths,
    TimeProvider timeProvider,
    ILogger<DatabaseInitializer> logger)
{
    public const int BackupsToKeep = 5;

    private readonly ILogger<DatabaseInitializer> _logger = logger;

    public string BackupDirectory => Path.Combine(paths.DataDirectory, "backups");

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(paths.DataDirectory);

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var pending = (await context.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToList();

        if (pending.Count > 0 && File.Exists(paths.DatabasePath))
        {
            await BackupAsync(context, cancellationToken).ConfigureAwait(false);
        }

        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken).ConfigureAwait(false);

        if (pending.Count > 0)
        {
            var names = string.Join(", ", pending);
            LogMigrated(pending.Count, names);
        }
    }

    private async Task BackupAsync(VintnerDbContext context, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(BackupDirectory);
        var stamp = timeProvider.GetUtcNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var target = Path.Combine(BackupDirectory, $"vintner-{stamp}.db");

        // VACUUM INTO produces a consistent copy including data still in the WAL file.
        var parameter = new SqliteParameter("$target", target);
        await context.Database.ExecuteSqlRawAsync("VACUUM INTO $target;", [parameter], cancellationToken).ConfigureAwait(false);
        LogBackedUp(target);

        foreach (var old in Directory.GetFiles(BackupDirectory, "vintner-*.db")
                     .OrderDescending(StringComparer.Ordinal)
                     .Skip(BackupsToKeep))
        {
            File.Delete(old);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Database backed up to {Path}")]
    private partial void LogBackedUp(string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied {Count} database migration(s): {Migrations}")]
    private partial void LogMigrated(int count, string migrations);
}
