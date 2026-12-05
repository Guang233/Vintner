using Vintner.Core.Launching;
using Vintner.Core.Metadata;

namespace Vintner.Core.Games;

/// <summary>A library entry (docs/03-data-model.md §2.1).</summary>
public sealed class Game
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public GameKind Kind { get; set; }

    public string Title { get; set; } = string.Empty;

    /// <summary>Optional title used for sorting (e.g. without leading articles).</summary>
    public string? SortTitle { get; set; }

    public string? OriginalTitle { get; set; }

    public string? Description { get; set; }

    /// <summary><c>YYYY-MM-DD</c>, <c>YYYY-MM</c> or <c>YYYY</c>.</summary>
    public string? ReleaseDate { get; set; }

    public List<string> Developers { get; set; } = [];

    public List<string> Publishers { get; set; } = [];

    public List<string> Tags { get; set; } = [];

    /// <summary>Fields the user edited; metadata refreshes never overwrite them (docs/03-data-model.md §4).</summary>
    public List<string> LockedFields { get; set; } = [];

    public MetadataStatus MetadataStatus { get; set; }

    public MediaRef? Cover { get; set; }

    public MediaRef? Hero { get; set; }

    public MediaRef? Logo { get; set; }

    public List<MediaRef> Screenshots { get; set; } = [];

    public string? Notes { get; set; }

    /// <summary>Root directory of the game files.</summary>
    public string InstallDirectory { get; set; } = string.Empty;

    public PlayStatus Status { get; set; } = PlayStatus.NotStarted;

    /// <summary>0–10, null when unrated.</summary>
    public int? Rating { get; set; }

    public bool IsFavorite { get; set; }

    public bool IsHidden { get; set; }

    public DateTimeOffset AddedAt { get; set; }

    public DateTimeOffset? LastPlayedAt { get; set; }

    /// <summary>Total tracked play time; denormalized from sessions for fast sorting.</summary>
    public long PlaytimeSeconds { get; set; }

    /// <summary>False when the game's files are gone (e.g. uninstalled in Steam); the entry is kept.</summary>
    public bool IsInstalled { get; set; } = true;

    /// <summary>Steam app id; required for <see cref="GameKind.Steam"/> games.</summary>
    public int? SteamAppId { get; set; }

    /// <summary>Total play time recorded by Steam (all local accounts), from the latest snapshot.</summary>
    public int? SteamPlaytimeMinutes { get; set; }

    public DateTimeOffset? SteamLastPlayedAt { get; set; }

    /// <summary>Play time source for Steam games (docs/modules/08-playtime.md §3).</summary>
    public PlaytimeMode PlaytimeMode { get; set; }

    /// <summary>Wine/Proton prefix of a translated game; created on first use.</summary>
    public Guid? PrefixId { get; set; }

    /// <summary>Game-level launch settings (inherits from global settings).</summary>
    public LaunchSettings Settings { get; set; } = new();

    public List<LaunchProfile> LaunchProfiles { get; set; } = [];

    public bool IsLocked(string field) => LockedFields.Contains(field, StringComparer.Ordinal);

    public void Lock(string field)
    {
        if (!IsLocked(field))
        {
            LockedFields.Add(field);
        }
    }

    /// <summary>The later of Vintner's and Steam's last-played time.</summary>
    public DateTimeOffset? EffectiveLastPlayedAt =>
        SteamLastPlayedAt is { } steam && (LastPlayedAt is null || steam > LastPlayedAt) ? steam : LastPlayedAt;

    public string EffectiveSortTitle => string.IsNullOrWhiteSpace(SortTitle) ? Title : SortTitle;

    public LaunchProfile? DefaultProfile =>
        LaunchProfiles.FirstOrDefault(p => p.IsDefault) ?? LaunchProfiles.OrderBy(p => p.SortOrder).FirstOrDefault();
}
