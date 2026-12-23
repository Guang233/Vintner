using Microsoft.Extensions.Logging;
using Vintner.Core.Games;

namespace Vintner.Core.Library;

public enum LibraryChangeKind
{
    Added,
    Updated,
    Removed,

    /// <summary>Many games changed at once (e.g. an import): reload everything.</summary>
    Reloaded,
}

public sealed record LibraryChange(LibraryChangeKind Kind, Guid GameId, Game? Game);

public sealed record AddGameRequest
{
    public required string Title { get; init; }

    public required GameKind Kind { get; init; }

    public required string InstallDirectory { get; init; }

    public required string MainExecutable { get; init; }

    public string? Arguments { get; init; }

    /// <summary>Additional executables added as secondary launch profiles (e.g. config tools).</summary>
    public IReadOnlyList<string> AdditionalExecutables { get; init; } = [];
}

/// <summary>Library use cases: add, edit and remove games (docs/modules/01-library.md).</summary>
public sealed partial class LibraryService(IGameRepository games, TimeProvider timeProvider, ILogger<LibraryService> logger)
{
    private readonly ILogger<LibraryService> _logger = logger;

    /// <summary>Raised after a change was persisted (on the calling thread).</summary>
    public event EventHandler<LibraryChange>? Changed;

    /// <summary>Tells listeners to reload after games were written in bulk.</summary>
    public void NotifyReloaded() => Changed?.Invoke(this, new LibraryChange(LibraryChangeKind.Reloaded, Guid.Empty, null));

    public Task<IReadOnlyList<Game>> GetAllAsync(CancellationToken cancellationToken = default) =>
        games.GetAllAsync(cancellationToken);

    public Task<Game?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        games.GetAsync(id, cancellationToken);

    public Task<IReadOnlyList<Game>> FindByExecutableAsync(string path, CancellationToken cancellationToken = default) =>
        games.FindByExecutableAsync(Path.GetFullPath(path), cancellationToken);

    public async Task<Game> AddAsync(AddGameRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var installDirectory = Path.GetFullPath(request.InstallDirectory);
        var game = new Game
        {
            Kind = request.Kind,
            Title = request.Title.Trim(),
            InstallDirectory = installDirectory,
            AddedAt = timeProvider.GetUtcNow(),
        };

        game.LaunchProfiles.Add(new LaunchProfile
        {
            GameId = game.Id,
            Name = string.Empty,
            IsDefault = true,
            SortOrder = 0,
            Executable = ToStoredPath(installDirectory, request.MainExecutable),
            Arguments = string.IsNullOrWhiteSpace(request.Arguments) ? null : request.Arguments,
        });

        var order = 1;
        foreach (var extra in request.AdditionalExecutables.Distinct(StringComparer.Ordinal))
        {
            game.LaunchProfiles.Add(new LaunchProfile
            {
                GameId = game.Id,
                Name = Path.GetFileNameWithoutExtension(extra),
                SortOrder = order++,
                Executable = ToStoredPath(installDirectory, extra),
            });
        }

        await games.AddAsync(game, cancellationToken).ConfigureAwait(false);
        LogAdded(game.Id, game.Title, game.Kind);
        Changed?.Invoke(this, new LibraryChange(LibraryChangeKind.Added, game.Id, game));
        return game;
    }

    /// <summary>Adds a fully prepared game (e.g. imported from Steam).</summary>
    public async Task AddAsync(Game game, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.AddedAt == default)
        {
            game.AddedAt = timeProvider.GetUtcNow();
        }

        await games.AddAsync(game, cancellationToken).ConfigureAwait(false);
        LogAdded(game.Id, game.Title, game.Kind);
        Changed?.Invoke(this, new LibraryChange(LibraryChangeKind.Added, game.Id, game));
    }

    public async Task UpdateAsync(Game game, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        await games.UpdateAsync(game, cancellationToken).ConfigureAwait(false);
        Changed?.Invoke(this, new LibraryChange(LibraryChangeKind.Updated, game.Id, game));
    }

    /// <summary>The game's folder was moved or renamed: everything recorded about the game stays (docs/modules/01-library.md §8).</summary>
    public async Task RelocateAsync(Guid gameId, string directory, CancellationToken cancellationToken = default)
    {
        if (await games.GetAsync(gameId, cancellationToken).ConfigureAwait(false) is not { } game)
        {
            return;
        }

        var from = game.InstallDirectory;
        GameFolder.Follow(game, from, Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)));
        await UpdateAsync(game, cancellationToken).ConfigureAwait(false);
        LogRelocated(game.Title, from, game.InstallDirectory);
    }

    /// <summary>Notifies listeners that a game changed outside this service (e.g. play time).</summary>
    public async Task RefreshAsync(Guid gameId, CancellationToken cancellationToken = default)
    {
        var game = await games.GetAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (game is not null)
        {
            Changed?.Invoke(this, new LibraryChange(LibraryChangeKind.Updated, game.Id, game));
        }
    }

    /// <summary>Removes the game from the library and optionally deletes its files.</summary>
    /// <exception cref="InvalidOperationException">The install directory is not safe to delete.</exception>
    public async Task DeleteAsync(Guid gameId, bool deleteFiles, CancellationToken cancellationToken = default)
    {
        var game = await games.GetAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (game is null)
        {
            return;
        }

        if (deleteFiles)
        {
            if (!IsSafeToDelete(game.InstallDirectory))
            {
                throw new InvalidOperationException($"Refusing to delete '{game.InstallDirectory}'.");
            }

            if (Directory.Exists(game.InstallDirectory))
            {
                Directory.Delete(game.InstallDirectory, recursive: true);
                LogFilesDeleted(game.InstallDirectory);
            }
        }

        await games.DeleteAsync(gameId, cancellationToken).ConfigureAwait(false);
        LogRemoved(game.Id, game.Title);
        Changed?.Invoke(this, new LibraryChange(LibraryChangeKind.Removed, gameId, null));
    }

    /// <summary>
    /// Guards against deleting system or home directories (docs/02-architecture.md §9):
    /// the path must be absolute, at least two levels deep, and not a well-known folder.
    /// </summary>
    public static bool IsSafeToDelete(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            return false;
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var root = Path.GetPathRoot(full) ?? string.Empty;
        var relative = full[root.Length..];
        var depth = relative.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).Length;
        if (depth < 2)
        {
            return false;
        }

        var forbidden = new[]
        {
            Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos,
        }
            .Select(Environment.GetFolderPath)
            .Where(p => !string.IsNullOrEmpty(p))
            .Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)));

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return !forbidden.Any(f => string.Equals(f, full, comparison));
    }

    private static string ToStoredPath(string installDirectory, string executable)
    {
        var full = Path.GetFullPath(executable);
        var relative = Path.GetRelativePath(installDirectory, full);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? full : relative;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Added game {GameId} '{Title}' ({Kind})")]
    private partial void LogAdded(Guid gameId, string title, GameKind kind);

    [LoggerMessage(Level = LogLevel.Information, Message = "「{Title}」 folder changed from {From} to {To}")]
    private partial void LogRelocated(string title, string from, string to);

    [LoggerMessage(Level = LogLevel.Information, Message = "Removed game {GameId} '{Title}'")]
    private partial void LogRemoved(Guid gameId, string title);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Deleted game files at {Path}")]
    private partial void LogFilesDeleted(string path);
}
