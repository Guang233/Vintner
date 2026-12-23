using Vintner.Core.Localization;

namespace Vintner.Core.Saves;

/// <summary>What the path of a <see cref="SaveLocation"/> is relative to, so backups survive a moved game or a rebuilt prefix.</summary>
public enum SaveRoot
{
    /// <summary>The game's install directory.</summary>
    Game,

    /// <summary>The user's directory: <c>drive_c/users/&lt;user&gt;</c> of the prefix, else the home directory.</summary>
    User,

    /// <summary>An absolute path.</summary>
    Absolute,

    /// <summary>A key below <c>HKEY_CURRENT_USER</c> of the prefix, with <c>\</c> separators (<see cref="SaveRegistry"/>).</summary>
    Registry,
}

/// <summary>A directory with save data, or with a <paramref name="Pattern"/> only matching files directly in it.</summary>
/// <param name="Path">With <c>/</c> separators; empty for the root itself (then there is a pattern).</param>
/// <param name="Pattern">A file name in which <c>*</c> stands for a number, such as <c>save*.dat</c>.</param>
public sealed record SaveLocation(SaveRoot Root, string Path, string? Pattern = null);

/// <summary>A place whose files changed while the game ran; the user decides whether it holds saves.</summary>
/// <param name="Recommended">Neither only configuration files nor suspiciously large.</param>
public sealed record SaveCandidate(SaveLocation Location, bool Recommended);

public enum SaveBackupTrigger
{
    /// <summary>After playing.</summary>
    Automatic,
    Manual,

    /// <summary>What a restore was about to overwrite.</summary>
    BeforeRestore,
    Imported,
}

/// <summary>Contents of <c>backup.json</c> in a backup archive.</summary>
public sealed record SaveBackupInfo
{
    public string Title { get; init; } = string.Empty;

    public DateTimeOffset CreatedAt { get; init; }

    public SaveBackupTrigger Trigger { get; init; }

    public int Files { get; init; }

    /// <summary>Hash of all paths and contents; equal when nothing changed.</summary>
    public string Fingerprint { get; init; } = string.Empty;

    /// <summary>Files are stored as <c>files/&lt;index in this list&gt;/&lt;path in the location&gt;</c>.</summary>
    public IReadOnlyList<SaveLocation> Locations { get; init; } = [];
}

public sealed record SaveBackup(string Path, long Bytes, SaveBackupInfo Info);

/// <summary>A location with where it is now and what is in it (for the registry the number of values).</summary>
public sealed record SaveLocationState(SaveLocation Location, string? HostPath, int Files, long Bytes, bool Recommended = true);

/// <summary>Everything about a game's saves.</summary>
public sealed record SaveState(
    IReadOnlyList<SaveLocationState> Locations,
    IReadOnlyList<SaveLocationState> Candidates,
    IReadOnlyList<SaveBackup> Backups);

/// <param name="Skipped">Files outside the game's current save locations, which were not written.</param>
public sealed record SaveRestoreResult(int Restored, int Skipped);

/// <summary>A save operation failed with a user-facing message.</summary>
public sealed class SaveException : Exception, IHasUserMessage
{
    public SaveException()
    {
    }

    public SaveException(string message)
        : base(message)
    {
    }

    public SaveException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public SaveException(LocalizableText userMessage, Exception? innerException = null)
        : base(userMessage?.Key, innerException)
    {
        UserMessage = userMessage;
    }

    public LocalizableText? UserMessage { get; }
}
