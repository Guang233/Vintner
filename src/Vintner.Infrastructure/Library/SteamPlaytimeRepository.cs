using Microsoft.EntityFrameworkCore;
using Vintner.Core.Steam;
using Vintner.Infrastructure.Persistence;

namespace Vintner.Infrastructure.Library;

internal sealed class SteamPlaytimeRepository(IDbContextFactory<VintnerDbContext> contextFactory) : ISteamPlaytimeRepository
{
    public async Task<IReadOnlyList<SteamPlaytimeSnapshot>> GetLatestAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        // A few rows per game: aggregate in memory (SQLite cannot translate the grouping).
        var all = await db.SteamPlaytimeSnapshots.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        return all
            .GroupBy(s => (s.AccountId, s.AppId))
            .Select(g => g.MaxBy(s => s.CapturedAt)!)
            .ToList();
    }

    public async Task AddAsync(IReadOnlyCollection<SteamPlaytimeSnapshot> snapshots, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.SteamPlaytimeSnapshots.AddRange(snapshots);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
