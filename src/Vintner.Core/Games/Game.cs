using Vintner.Core.Launching;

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

    /// <summary>Wine/Proton prefix of a translated game; created on first use.</summary>
    public Guid? PrefixId { get; set; }

    /// <summary>Game-level launch settings (inherits from global settings).</summary>
    public LaunchSettings Settings { get; set; } = new();

    public List<LaunchProfile> LaunchProfiles { get; set; } = [];

    public string EffectiveSortTitle => string.IsNullOrWhiteSpace(SortTitle) ? Title : SortTitle;

    public LaunchProfile? DefaultProfile =>
        LaunchProfiles.FirstOrDefault(p => p.IsDefault) ?? LaunchProfiles.OrderBy(p => p.SortOrder).FirstOrDefault();
}
