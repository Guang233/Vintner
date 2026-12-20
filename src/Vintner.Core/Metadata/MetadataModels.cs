namespace Vintner.Core.Metadata;

/// <summary>Metadata sources (docs/modules/06-metadata.md §2).</summary>
public enum MetadataProviderId
{
    Vndb,
    Bangumi,
    Steam,
    SteamGridDb,
}

/// <summary>Where a game stands in the matching flow (docs/modules/06-metadata.md §5).</summary>
public enum MetadataStatus
{
    /// <summary>Never looked up.</summary>
    None,

    /// <summary>Matched automatically or by the user.</summary>
    Matched,

    /// <summary>Candidates found but none was certain enough; the user should confirm.</summary>
    Pending,

    /// <summary>Nothing usable was found.</summary>
    NotFound,
}

/// <summary>An image: a downloaded file and/or its source URL.</summary>
public sealed record MediaRef
{
    /// <summary>Absolute path of the downloaded file, or null when only the URL is known.</summary>
    public string? LocalPath { get; init; }

    public string? Url { get; init; }

    public string? ThumbnailUrl { get; init; }

    public bool IsNsfw { get; init; }

    /// <summary>
    /// Rated free of sexual and violent content by its source (VNDB's image votes); null when
    /// the source does not say. Stricter than <see cref="IsNsfw"/>: only such images are picked
    /// on their own to stand in for missing artwork.
    /// </summary>
    public bool? IsSafe { get; init; }

    /// <summary>Pixel size, when the source tells it.</summary>
    public int? Width { get; init; }

    public int? Height { get; init; }

    /// <summary>Where it came from (provider name or <c>User</c>).</summary>
    public string? Source { get; init; }

    /// <summary>Path when downloaded, else the URL.</summary>
    public string? Display => LocalPath ?? Url;
}

public enum MediaKind
{
    Cover,
    Hero,
    Logo,
}

/// <summary>A search hit (docs/modules/06-metadata.md §5).</summary>
public sealed record MetadataCandidate
{
    public required MetadataProviderId Provider { get; init; }

    public required string ExternalId { get; init; }

    public required string Title { get; init; }

    /// <summary>All titles and aliases in every language, used for matching.</summary>
    public IReadOnlyList<string> Titles { get; init; } = [];

    public string? OriginalTitle { get; init; }

    public int? Year { get; init; }

    public IReadOnlyList<string> Developers { get; init; } = [];

    public string? ThumbnailUrl { get; init; }

    public bool IsNsfw { get; init; }

    /// <summary>0..1, filled by <see cref="TitleMatcher.Score"/>.</summary>
    public double Confidence { get; init; }

    public string? Url { get; init; }
}

/// <summary>Full information from one provider.</summary>
public sealed record MetadataDetails
{
    public required MetadataProviderId Provider { get; init; }

    public required string ExternalId { get; init; }

    public required string Title { get; init; }

    /// <summary>Title in the original language/script.</summary>
    public string? OriginalTitle { get; init; }

    /// <summary>Titles by language tag (<c>ja</c>, <c>en</c>, <c>zh-Hans</c>, …).</summary>
    public IReadOnlyDictionary<string, string> LocalizedTitles { get; init; } = new Dictionary<string, string>();

    public IReadOnlyList<string> Aliases { get; init; } = [];

    public string? Description { get; init; }

    /// <summary><c>YYYY-MM-DD</c>, <c>YYYY-MM</c> or <c>YYYY</c>.</summary>
    public string? ReleaseDate { get; init; }

    public IReadOnlyList<string> Developers { get; init; } = [];

    public IReadOnlyList<string> Publishers { get; init; } = [];

    public IReadOnlyList<string> Tags { get; init; } = [];

    public MediaRef? Cover { get; init; }

    public MediaRef? Hero { get; init; }

    public MediaRef? Logo { get; init; }

    public IReadOnlyList<MediaRef> Screenshots { get; init; } = [];

    /// <summary>Steam AppID found by this provider (e.g. VNDB external links), for SteamGridDB lookups.</summary>
    public int? SteamAppId { get; init; }

    public string? Url { get; init; }

    /// <summary>The provider's raw response, kept for offline re-merging.</summary>
    public string? Raw { get; init; }
}

/// <summary>What we know about a game before asking providers.</summary>
public sealed record MetadataClues
{
    public required string Title { get; init; }

    /// <summary>Other names worth trying (directory name, executable product name).</summary>
    public IReadOnlyList<string> AlternateNames { get; init; } = [];

    public int? SteamAppId { get; init; }

    public bool IsLikelyVisualNovel { get; init; }
}

/// <summary>Link between a game and an entry of a provider (docs/03-data-model.md §2.7).</summary>
public sealed class MetadataLink
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid GameId { get; set; }

    public MetadataProviderId Provider { get; set; }

    public string ExternalId { get; set; } = string.Empty;

    public double Confidence { get; set; }

    public DateTimeOffset MatchedAt { get; set; }

    public DateTimeOffset LastFetchedAt { get; set; }

    public string? RawSnapshot { get; set; }
}

public interface IMetadataLinkRepository
{
    Task<IReadOnlyList<MetadataLink>> GetForGameAsync(Guid gameId, CancellationToken cancellationToken = default);

    /// <summary>Inserts or replaces the link for (game, provider).</summary>
    Task UpsertAsync(MetadataLink link, CancellationToken cancellationToken = default);

    Task DeleteForGameAsync(Guid gameId, CancellationToken cancellationToken = default);
}

/// <summary>A source of game information (docs/modules/06-metadata.md §2).</summary>
public interface IMetadataProvider
{
    MetadataProviderId Id { get; }

    /// <summary>False when required credentials are missing; the provider is skipped.</summary>
    bool IsAvailable { get; }

    Task<IReadOnlyList<MetadataCandidate>> SearchAsync(string query, CancellationToken cancellationToken = default);

    Task<MetadataDetails?> GetDetailsAsync(string externalId, CancellationToken cancellationToken = default);

    /// <summary>Extracts an id from a pasted URL or id (<c>https://vndb.org/v17</c>, <c>v17</c>), or null.</summary>
    string? ParseId(string text);
}

/// <summary>Artwork-only source (SteamGridDB).</summary>
public interface IArtworkProvider
{
    bool IsAvailable { get; }

    /// <summary>Candidate images of one kind, best first.</summary>
    Task<IReadOnlyList<MediaRef>> GetArtworkAsync(MediaKind kind, int? steamAppId, string title, CancellationToken cancellationToken = default);
}

/// <summary>Secrets entered by the user (API keys, tokens). Vintner ships none (constraint C-2).</summary>
public interface ICredentialStore
{
    /// <summary>Cached value, or null. Call <see cref="LoadAsync"/> once at startup.</summary>
    string? GetValue(string name);

    Task LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Stores a secret; null or empty removes it.</summary>
    Task SetAsync(string name, string? value, CancellationToken cancellationToken = default);

    /// <summary>Human-readable storage location (e.g. "Secret Service", file path).</summary>
    string Backend { get; }
}

/// <summary>Shared metadata options (the interface language for localized titles and descriptions).</summary>
public sealed class MetadataOptions
{
    /// <summary>BCP 47 name such as <c>en</c>, <c>ja</c>, <c>zh-Hans</c>.</summary>
    public string Language { get; set; } = "en";
}

public static class CredentialNames
{
    public const string GitHubToken = "github-token";
    public const string SteamGridDbKey = "steamgriddb-api-key";
    public const string BangumiToken = "bangumi-access-token";

    public static IReadOnlyList<string> All { get; } = [GitHubToken, SteamGridDbKey, BangumiToken];
}
