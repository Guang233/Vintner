namespace Vintner.Core.Platform;

/// <summary>
/// Well-known directories used by Vintner. Resolved per platform
/// (XDG base directories on Linux, %LOCALAPPDATA% or portable mode on Windows).
/// </summary>
public interface IAppPaths
{
    /// <summary>User configuration (settings.json).</summary>
    string ConfigDirectory { get; }

    /// <summary>Persistent application data (database, media, prefixes, runners).</summary>
    string DataDirectory { get; }

    /// <summary>Disposable cache data (HTTP cache, thumbnails, partial downloads).</summary>
    string CacheDirectory { get; }

    /// <summary>State that should persist but is not important user data (logs).</summary>
    string StateDirectory { get; }

    string LogsDirectory => Path.Combine(StateDirectory, "logs");

    string DatabasePath => Path.Combine(DataDirectory, "vintner.db");

    string SettingsPath => Path.Combine(ConfigDirectory, "settings.json");

    /// <summary>Creates all base directories if they do not exist.</summary>
    void EnsureCreated()
    {
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(CacheDirectory);
        Directory.CreateDirectory(StateDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}

/// <summary>Immutable implementation of <see cref="IAppPaths"/>.</summary>
public sealed record AppPaths(
    string ConfigDirectory,
    string DataDirectory,
    string CacheDirectory,
    string StateDirectory) : IAppPaths;
