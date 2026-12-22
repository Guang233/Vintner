using Microsoft.EntityFrameworkCore;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Infrastructure.Persistence;

namespace Vintner.Infrastructure.Library;

internal sealed class GameRepository(IDbContextFactory<VintnerDbContext> contextFactory) : IGameRepository
{
    public async Task<IReadOnlyList<Game>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.Games.AsNoTracking()
            .Include(g => g.LaunchProfiles)
            .AsSplitQuery()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<Game?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.Games.AsNoTracking()
            .Include(g => g.LaunchProfiles)
            .FirstOrDefaultAsync(g => g.Id == id, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task AddAsync(Game game, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.Games.Add(game);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateAsync(Game game, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var existing = await db.Games
            .Include(g => g.LaunchProfiles)
            .FirstOrDefaultAsync(g => g.Id == game.Id, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Game {game.Id} does not exist.");

        // Play time is owned by the session repository; never overwrite it from a stale copy.
        var playtime = existing.PlaytimeSeconds;
        var lastPlayed = existing.LastPlayedAt;
        db.Entry(existing).CurrentValues.SetValues(game);
        existing.PlaytimeSeconds = playtime;
        existing.LastPlayedAt = lastPlayed;

        var incoming = game.LaunchProfiles.ToDictionary(p => p.Id);
        foreach (var profile in existing.LaunchProfiles.ToList())
        {
            if (incoming.Remove(profile.Id, out var updated))
            {
                db.Entry(profile).CurrentValues.SetValues(updated);
            }
            else
            {
                existing.LaunchProfiles.Remove(profile);
                db.LaunchProfiles.Remove(profile);
            }
        }

        foreach (var added in incoming.Values)
        {
            // Ids are generated client-side, so EF must be told these rows are new.
            added.GameId = existing.Id;
            db.LaunchProfiles.Add(added);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await db.Games.Where(g => g.Id == id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Game>> FindByExecutableAsync(string executablePath, CancellationToken cancellationToken = default)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var all = await GetAllAsync(cancellationToken).ConfigureAwait(false);
        return all
            .Where(g => g.LaunchProfiles.Any(p => string.Equals(p.ResolveExecutablePath(g.InstallDirectory), executablePath, comparison)))
            .ToList();
    }
}

internal sealed class PlaySessionRepository(IDbContextFactory<VintnerDbContext> contextFactory) : IPlaySessionRepository
{
    public async Task AddAsync(PlaySession session, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.PlaySessions.Add(session);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateAsync(PlaySession session, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.PlaySessions.Update(session);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task CompleteAsync(PlaySession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var exists = await db.PlaySessions.AnyAsync(s => s.Id == session.Id, cancellationToken).ConfigureAwait(false);
        if (exists)
        {
            db.PlaySessions.Update(session);
        }
        else
        {
            db.PlaySessions.Add(session);
        }

        var game = await db.Games.FirstOrDefaultAsync(g => g.Id == session.GameId, cancellationToken).ConfigureAwait(false);
        if (game is not null)
        {
            // Estimated Steam sessions only feed the charts; Steam's own total is kept separately
            // (docs/modules/08-playtime.md §3).
            if (session.Source != SessionSource.SteamDelta)
            {
                game.PlaytimeSeconds += session.DurationSeconds;
            }

            var ended = session.EndedAt ?? session.LastHeartbeatAt;
            if (game.LastPlayedAt is null || ended > game.LastPlayedAt)
            {
                game.LastPlayedAt = ended;
            }

            if (game.Status == PlayStatus.NotStarted && session.DurationSeconds > 0)
            {
                game.Status = PlayStatus.Playing;
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ReviseAsync(PlaySession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var before = await db.PlaySessions.FirstOrDefaultAsync(s => s.Id == session.Id, cancellationToken).ConfigureAwait(false);
        var counted = before is null ? 0 : Counted(before);
        if (before is null)
        {
            db.PlaySessions.Add(session);
        }
        else
        {
            db.Entry(before).CurrentValues.SetValues(session);
        }

        await SaveAndTotalAsync(db, session.GameId, Counted(session) - counted, cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var session = await db.PlaySessions.FirstOrDefaultAsync(s => s.Id == id && s.State != SessionState.Running, cancellationToken).ConfigureAwait(false);
        if (session is null)
        {
            return;
        }

        db.PlaySessions.Remove(session);
        await SaveAndTotalAsync(db, session.GameId, -Counted(session), cancellationToken).ConfigureAwait(false);
    }

    // Estimated Steam sessions are not part of Vintner's total (see CompleteAsync).
    private static long Counted(PlaySession session) => session.Source == SessionSource.SteamDelta ? 0 : session.DurationSeconds;

    private static async Task SaveAndTotalAsync(VintnerDbContext db, Guid gameId, long difference, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (await db.Games.FirstOrDefaultAsync(g => g.Id == gameId, cancellationToken).ConfigureAwait(false) is { } game)
        {
            game.PlaytimeSeconds = Math.Max(0, game.PlaytimeSeconds + difference);
            var finished = await db.PlaySessions.AsNoTracking()
                .Where(s => s.GameId == gameId && s.State != SessionState.Running)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            game.LastPlayedAt = finished.Count == 0 ? null : finished.Max(s => s.EndedAt ?? s.LastHeartbeatAt);
            if (game.Status == PlayStatus.NotStarted && difference > 0)
            {
                game.Status = PlayStatus.Playing;
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PlaySession>> GetForGameAsync(Guid gameId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.PlaySessions.AsNoTracking()
            .Where(s => s.GameId == gameId)
            .OrderByDescending(s => s.StartedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PlaySession>> GetRunningAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.PlaySessions.AsNoTracking()
            .Where(s => s.State == SessionState.Running)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PlaySession>> GetFinishedAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.PlaySessions.AsNoTracking()
            .Where(s => s.State != SessionState.Running)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
