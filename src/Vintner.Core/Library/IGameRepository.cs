using Vintner.Core.Games;

namespace Vintner.Core.Library;

public interface IGameRepository
{
    /// <summary>All games including their launch profiles.</summary>
    Task<IReadOnlyList<Game>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<Game?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task AddAsync(Game game, CancellationToken cancellationToken = default);

    /// <summary>Saves the game and replaces its launch profiles.</summary>
    Task UpdateAsync(Game game, CancellationToken cancellationToken = default);

    /// <summary>Deletes the game together with its profiles and sessions.</summary>
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Finds games whose profiles point at <paramref name="executablePath"/> (duplicate detection).</summary>
    Task<IReadOnlyList<Game>> FindByExecutableAsync(string executablePath, CancellationToken cancellationToken = default);
}

public interface IPlaySessionRepository
{
    Task AddAsync(PlaySession session, CancellationToken cancellationToken = default);

    /// <summary>Persists a running session's heartbeat and duration so far.</summary>
    Task UpdateAsync(PlaySession session, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves a finished session and, in the same transaction, adds its duration to the
    /// game's total and updates the game's last-played time.
    /// </summary>
    Task CompleteAsync(PlaySession session, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds or changes a finished session by hand (FR-PT-03). The game's total changes by the
    /// difference and its last-played time follows its sessions.
    /// </summary>
    Task ReviseAsync(PlaySession session, CancellationToken cancellationToken = default);

    /// <summary>Deletes a finished session and takes its time off the game's total.</summary>
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PlaySession>> GetForGameAsync(Guid gameId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PlaySession>> GetRunningAsync(CancellationToken cancellationToken = default);

    /// <summary>All sessions that are no longer running, for statistics.</summary>
    Task<IReadOnlyList<PlaySession>> GetFinishedAsync(CancellationToken cancellationToken = default);
}
