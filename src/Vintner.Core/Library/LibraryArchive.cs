namespace Vintner.Core.Library;

/// <summary>What to do with an imported game whose id is already in the library.</summary>
public enum ImportConflict
{
    Skip,
    Overwrite,

    /// <summary>Import as a separate game (new id).</summary>
    KeepBoth,
}

/// <summary>Replaces the start of paths, e.g. <c>/home/old/Games</c> → <c>/mnt/games</c>.</summary>
public sealed record PathMapping(string From, string To);

/// <summary><c>manifest.json</c> of an export (docs/03-data-model.md §6).</summary>
public sealed record ArchiveManifest
{
    public const string FormatName = "vintner-export";
    public const int CurrentVersion = 1;

    public string Format { get; init; } = FormatName;

    public int Version { get; init; } = CurrentVersion;

    public string AppVersion { get; init; } = string.Empty;

    public DateTimeOffset ExportedAt { get; init; }

    /// <summary>The exporting machine's data directory (media paths are relative to it).</summary>
    public string SourceDataDirectory { get; init; } = string.Empty;

    /// <summary><c>linux</c> or <c>windows</c>.</summary>
    public string Platform { get; init; } = string.Empty;

    public int Games { get; init; }

    public int Sessions { get; init; }

    public int Collections { get; init; }

    public bool HasMedia { get; init; }

    public bool HasSettings { get; init; }
}

public sealed record ImportPreview(
    ArchiveManifest Manifest,
    int NewGames,
    int ConflictingGames,
    int MissingDirectories,

    /// <summary>Folders of games whose install directory does not exist here, most games first.</summary>
    IReadOnlyList<string> SuggestedPrefixes);

public sealed record ImportOptions
{
    public ImportConflict Conflict { get; init; } = ImportConflict.Skip;

    public IReadOnlyList<PathMapping> Mappings { get; init; } = [];

    /// <summary>Also restore the exported settings (paths remapped).</summary>
    public bool ImportSettings { get; init; }
}

public sealed record ImportResult(int Added, int Replaced, int Skipped, int Sessions, int Collections);

/// <summary>Backup and migration of the library (FR-LIB-11, docs/modules/01-library.md §7).</summary>
public interface ILibraryArchive
{
    /// <summary>Writes <c>vintner-export.zip</c>: games, sessions, collections, metadata links, Steam snapshots, settings and media.</summary>
    Task<ArchiveManifest> ExportAsync(string destination, bool includeMedia, CancellationToken cancellationToken = default);

    /// <exception cref="InvalidDataException">Not a Vintner export, or from a newer version.</exception>
    Task<ImportPreview> PreviewAsync(string archive, CancellationToken cancellationToken = default);

    Task<ImportResult> ImportAsync(string archive, ImportOptions options, CancellationToken cancellationToken = default);
}

/// <summary>Path prefix replacement across machines (and between Windows and Linux paths).</summary>
public static class PathRemap
{
    private const int MaxSuggestions = 8;

    /// <summary>Applies the longest matching mapping; separators follow the target.</summary>
    public static string Apply(string path, IReadOnlyList<PathMapping> mappings)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(mappings);
        foreach (var mapping in mappings.Where(m => m.From.Length > 0).OrderByDescending(m => Normalize(m.From).Length))
        {
            var from = Normalize(mapping.From).TrimEnd('/');
            var normalized = Normalize(path);
            var comparison = LooksLikeWindows(mapping.From) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (normalized.Equals(from, comparison) || normalized.StartsWith(from + "/", comparison))
            {
                var rest = normalized[from.Length..].TrimStart('/');
                var to = mapping.To.TrimEnd('/', '\\');
                var separator = LooksLikeWindows(to) ? '\\' : '/';
                return rest.Length == 0 ? to : to + separator + rest.Replace('/', separator);
            }
        }

        return path;
    }

    /// <summary>Parent folders of missing install directories, the most common first.</summary>
    public static IReadOnlyList<string> Suggest(IEnumerable<string> missingDirectories)
    {
        ArgumentNullException.ThrowIfNull(missingDirectories);
        return missingDirectories
            .Select(d => Parent(d.TrimEnd('/', '\\')))
            .Where(p => p.Length > 0)
            .GroupBy(p => p, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Key)
            .Take(MaxSuggestions)
            .ToList();
    }

    private static string Parent(string path)
    {
        var index = path.LastIndexOfAny(['/', '\\']);
        return index <= 0 ? string.Empty : path[..index];
    }

    private static string Normalize(string path) => path.Replace('\\', '/');

    private static bool LooksLikeWindows(string path) =>
        (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':') || path.StartsWith(@"\\", StringComparison.Ordinal);
}
