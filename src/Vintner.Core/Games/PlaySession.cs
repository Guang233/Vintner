namespace Vintner.Core.Games;

/// <summary>One play session, the smallest unit of play time (docs/modules/08-playtime.md).</summary>
public sealed class PlaySession
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid GameId { get; set; }

    public Guid? LaunchProfileId { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>Played seconds, excluding time the system was suspended.</summary>
    public long DurationSeconds { get; set; }

    public SessionSource Source { get; set; } = SessionSource.Tracked;

    public SessionState State { get; set; } = SessionState.Running;

    public DateTimeOffset LastHeartbeatAt { get; set; }

    public int? ExitCode { get; set; }

    /// <summary>How the process was tracked (e.g. <c>cgroup</c>, <c>environ</c>, <c>job</c>), for diagnostics.</summary>
    public string? TrackingMethod { get; set; }
}
