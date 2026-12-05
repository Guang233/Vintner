using Microsoft.EntityFrameworkCore;
using Vintner.Core.Prefixes;
using Vintner.Infrastructure.Persistence;

namespace Vintner.Infrastructure.Library;

internal sealed class PrefixRepository(IDbContextFactory<VintnerDbContext> contextFactory) : IPrefixRepository
{
    public async Task<IReadOnlyList<Prefix>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.Prefixes.AsNoTracking().OrderBy(p => p.Name).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Prefix?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.Prefixes.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, cancellationToken).ConfigureAwait(false);
    }

    public async Task AddAsync(Prefix prefix, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.Prefixes.Add(prefix);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateAsync(Prefix prefix, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.Prefixes.Update(prefix);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        // ExecuteDelete bypasses EF's SetNull handling; SQLite enforces it through the foreign key.
        await db.Games.Where(g => g.PrefixId == id).ExecuteUpdateAsync(s => s.SetProperty(g => g.PrefixId, (Guid?)null), cancellationToken)
            .ConfigureAwait(false);
        await db.Prefixes.Where(p => p.Id == id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<Guid, int>> CountGamesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.Games.Where(g => g.PrefixId != null)
            .GroupBy(g => g.PrefixId!.Value)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken)
            .ConfigureAwait(false);
    }
}
