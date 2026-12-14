namespace Vintner.Core.Net;

/// <summary>A downloadable file of a release.</summary>
/// <param name="Sha256">Lowercase hex SHA-256 the host publishes for the file (GitHub's <c>digest</c>), if any.</param>
public sealed record ReleaseAsset(string Name, Uri DownloadUrl, long Size, string? Sha256 = null);

/// <summary>A release of a GitHub repository (or compatible source).</summary>
public sealed record ReleaseInfo
{
    public required string Tag { get; init; }

    public string? Name { get; init; }

    public bool IsPrerelease { get; init; }

    public DateTimeOffset? PublishedAt { get; init; }

    public IReadOnlyList<ReleaseAsset> Assets { get; init; } = [];
}

/// <summary>Lists releases of a repository (docs/modules/02-runners.md §3.1).</summary>
public interface IReleaseClient
{
    /// <param name="repository"><c>owner/name</c>.</param>
    Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(string repository, CancellationToken cancellationToken = default);
}

/// <summary>Downloads files with resume support.</summary>
public interface IFileDownloader
{
    /// <summary>
    /// Downloads <paramref name="url"/> to <paramref name="destination"/>. A partial
    /// <c>destination.part</c> from an earlier attempt is resumed when the server supports ranges.
    /// </summary>
    /// <param name="progress">Receives (bytes received, total bytes or null).</param>
    Task DownloadAsync(Uri url, string destination, IProgress<(long Received, long? Total)>? progress, CancellationToken cancellationToken = default);

    Task<string> GetStringAsync(Uri url, CancellationToken cancellationToken = default);
}

/// <summary>Extracts archives (<c>.tar.gz</c>, <c>.tar.xz</c>, <c>.tar.zst</c>, <c>.tar</c>).</summary>
public interface IArchiveExtractor
{
    /// <summary>Extracts into an existing empty directory, keeping symbolic links and permissions.</summary>
    Task ExtractAsync(string archive, string destination, CancellationToken cancellationToken = default);
}
