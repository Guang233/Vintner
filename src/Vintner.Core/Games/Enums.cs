namespace Vintner.Core.Games;

/// <summary>How a game is run (docs/01-requirements.md §2.5).</summary>
public enum GameKind
{
    /// <summary>Runs natively on the current OS.</summary>
    Native,

    /// <summary>Windows game run through a runner (Proton/Wine). Linux only.</summary>
    Translated,

    /// <summary>Installed and launched by Steam.</summary>
    Steam,
}

/// <summary>User-managed play status (FR-LIB-06).</summary>
public enum PlayStatus
{
    NotStarted,
    Playing,
    Completed,
    Abandoned,
    OnHold,
}

public enum SessionSource
{
    /// <summary>Recorded by Vintner's process tracking.</summary>
    Tracked,

    /// <summary>Entered by the user.</summary>
    Manual,

    /// <summary>Derived from Steam play time snapshots (M4).</summary>
    SteamDelta,
}

public enum SessionState
{
    Running,
    Completed,

    /// <summary>Closed after a Vintner crash using the last heartbeat.</summary>
    Recovered,
}

/// <summary>Which play time counts for a Steam game (docs/modules/08-playtime.md §3).</summary>
public enum PlaytimeMode
{
    /// <summary>Use the global setting.</summary>
    Inherit,

    /// <summary>Only sessions tracked by Vintner and manual sessions.</summary>
    Vintner,

    /// <summary>Steam's own total.</summary>
    Steam,

    /// <summary>Show both; Steam's total is used for sorting.</summary>
    Both,
}
