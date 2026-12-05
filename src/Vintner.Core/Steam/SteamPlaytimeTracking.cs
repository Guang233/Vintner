using Vintner.Core.Games;

namespace Vintner.Core.Steam;

/// <summary>Steam's play time for one app and account at one point in time (docs/03-data-model.md §2.9).</summary>
public sealed class SteamPlaytimeSnapshot
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public long AccountId { get; set; }

    public int AppId { get; set; }

    public int TotalMinutes { get; set; }

    public DateTimeOffset? LastPlayed { get; set; }

    public DateTimeOffset CapturedAt { get; set; }
}

public interface ISteamPlaytimeRepository
{
    /// <summary>The newest snapshot of every (account, app) pair.</summary>
    Task<IReadOnlyList<SteamPlaytimeSnapshot>> GetLatestAsync(CancellationToken cancellationToken = default);

    Task AddAsync(IReadOnlyCollection<SteamPlaytimeSnapshot> snapshots, CancellationToken cancellationToken = default);
}

/// <summary>Play time figures of a game under its effective <see cref="PlaytimeMode"/>.</summary>
/// <param name="Mode">Effective mode (never <see cref="PlaytimeMode.Inherit"/>).</param>
/// <param name="VintnerSeconds">Tracked and manual sessions.</param>
/// <param name="SteamSeconds">Steam's total, when known.</param>
public sealed record PlaytimeSummary(PlaytimeMode Mode, long VintnerSeconds, long? SteamSeconds)
{
    /// <summary>The value used for display and sorting.</summary>
    public long PrimarySeconds => Mode == PlaytimeMode.Vintner || SteamSeconds is null ? VintnerSeconds : SteamSeconds.Value;

    /// <summary>Both values are shown.</summary>
    public bool ShowsBoth => Mode == PlaytimeMode.Both && SteamSeconds is not null;
}

/// <summary>Play time rules (docs/modules/08-playtime.md §3, docs/modules/07-steam.md §5.2).</summary>
public static class SteamPlaytimeRules
{
    /// <summary>Steam stores minutes, so smaller differences are rounding.</summary>
    private static readonly TimeSpan MinimumDelta = TimeSpan.FromMinutes(2);

    /// <summary>Tolerance between Steam's last-played time and Vintner's detected start.</summary>
    private static readonly TimeSpan StartSlack = TimeSpan.FromMinutes(1);

    public static PlaytimeMode EffectiveMode(Game game, PlaytimeMode globalMode)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.Kind != GameKind.Steam)
        {
            return PlaytimeMode.Vintner;
        }

        var mode = game.PlaytimeMode == PlaytimeMode.Inherit ? globalMode : game.PlaytimeMode;
        return mode == PlaytimeMode.Inherit ? PlaytimeMode.Both : mode;
    }

    public static PlaytimeSummary Summarize(Game game, PlaytimeMode globalMode)
    {
        ArgumentNullException.ThrowIfNull(game);
        var mode = EffectiveMode(game, globalMode);
        return new PlaytimeSummary(mode, game.PlaytimeSeconds, game.Kind == GameKind.Steam && game.SteamPlaytimeMinutes is { } m ? m * 60L : null);
    }

    /// <summary>
    /// Estimates a session for play time Steam recorded but Vintner did not (e.g. the game was
    /// started from the Steam client while Vintner was closed). Tracked sessions not yet included
    /// in the previous snapshot are subtracted: those that ended after it was taken, and those
    /// that started after Steam's previous last-played time (Steam may write
    /// <c>localconfig.vdf</c> late, so a session before the snapshot can still be missing from it).
    /// </summary>
    /// <returns>A <see cref="SessionSource.SteamDelta"/> session, or null when nothing is missing.</returns>
    public static PlaySession? EstimateMissingSession(
        Guid gameId,
        SteamPlaytimeSnapshot previous,
        SteamPlaytime current,
        IEnumerable<PlaySession> sessions,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(sessions);
        var deltaMinutes = current.Minutes - previous.TotalMinutes;
        if (deltaMinutes <= 0)
        {
            return null;
        }

        var windowStart = previous.LastPlayed is { } last ? last + StartSlack : DateTimeOffset.MinValue;
        var tracked = sessions
            .Where(s => s.GameId == gameId && s.Source == SessionSource.Tracked
                        && ((s.EndedAt ?? now) > previous.CapturedAt || s.StartedAt > windowStart))
            .Sum(s => s.DurationSeconds);

        var missing = TimeSpan.FromMinutes(deltaMinutes) - TimeSpan.FromSeconds(tracked);
        if (missing < MinimumDelta)
        {
            return null;
        }

        var end = current.LastPlayed is { } played && played > previous.CapturedAt && played <= now ? played : now;
        return new PlaySession
        {
            GameId = gameId,
            StartedAt = end - missing,
            EndedAt = end,
            LastHeartbeatAt = end,
            DurationSeconds = (long)missing.TotalSeconds,
            Source = SessionSource.SteamDelta,
            State = SessionState.Completed,
            TrackingMethod = "steam-delta",
        };
    }
}
