using Microsoft.EntityFrameworkCore;
using Vintner.Core.Metadata;
using Vintner.Infrastructure.Persistence;

namespace Vintner.Infrastructure.Library;

internal sealed class MetadataLinkRepository(IDbContextFactory<VintnerDbContext> contextFactory) : IMetadataLinkRepository
{
    public async Task<IReadOnlyList<MetadataLink>> GetForGameAsync(Guid gameId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.MetadataLinks.AsNoTracking().Where(l => l.GameId == gameId).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpsertAsync(MetadataLink link, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(link);
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var existing = await db.MetadataLinks
            .FirstOrDefaultAsync(l => l.GameId == link.GameId && l.Provider == link.Provider, cancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
        {
            db.MetadataLinks.Add(link);
        }
        else
        {
            existing.ExternalId = link.ExternalId;
            existing.Confidence = link.Confidence;
            existing.MatchedAt = existing.ExternalId == link.ExternalId ? existing.MatchedAt : link.MatchedAt;
            existing.LastFetchedAt = link.LastFetchedAt;
            existing.RawSnapshot = link.RawSnapshot;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteForGameAsync(Guid gameId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await db.MetadataLinks.Where(l => l.GameId == gameId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }
}
