using System.Runtime.Versioning;
using Vintner.Core.Platform;

namespace Vintner.Platform.Linux;

/// <summary>
/// Resolves Vintner directories following the XDG Base Directory Specification.
/// </summary>
public static class XdgAppPaths
{
    public const string AppDirectoryName = "vintner";

    [SupportedOSPlatform("linux")]
    public static AppPaths Resolve() =>
        Resolve(Environment.GetEnvironmentVariable, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <param name="getEnvironmentVariable">Environment lookup (injected for tests).</param>
    /// <param name="home">The user's home directory.</param>
    public static AppPaths Resolve(Func<string, string?> getEnvironmentVariable, string home)
    {
        string Base(string variable, params string[] fallback) => BaseDirectory(getEnvironmentVariable(variable), home, fallback);

        return new AppPaths(
            ConfigDirectory: Path.Combine(Base("XDG_CONFIG_HOME", ".config"), AppDirectoryName),
            DataDirectory: Path.Combine(Base("XDG_DATA_HOME", ".local", "share"), AppDirectoryName),
            CacheDirectory: Path.Combine(Base("XDG_CACHE_HOME", ".cache"), AppDirectoryName),
            StateDirectory: Path.Combine(Base("XDG_STATE_HOME", ".local", "state"), AppDirectoryName));
    }

    /// <param name="value">The variable's value; the spec requires absolute paths, so relative values are ignored.</param>
    /// <param name="home">The user's home directory.</param>
    /// <param name="fallback">The default, below <paramref name="home"/>.</param>
    internal static string BaseDirectory(string? value, string home, params string[] fallback) =>
        !string.IsNullOrWhiteSpace(value) && Path.IsPathRooted(value) ? value : Path.Combine([home, .. fallback]);
}
