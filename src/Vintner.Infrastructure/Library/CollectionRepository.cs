using Microsoft.EntityFrameworkCore;
using Vintner.Core.Library;
using Vintner.Infrastructure.Persistence;

namespace Vintner.Infrastructure.Library;

internal sealed class CollectionRepository(IDbContextFactory<VintnerDbContext> contextFactory) : ICollectionRepository
{
    public async Task<IReadOnlyList<GameCollection>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.Collections.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task AddAsync(GameCollection collection, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.Collections.Add(collection);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateAsync(GameCollection collection, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.Collections.Update(collection);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await db.Collections.Where(c => c.Id == id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }
}
