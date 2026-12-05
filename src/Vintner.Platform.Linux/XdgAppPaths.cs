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
        string Base(string variable, params string[] fallback)
        {
            var value = getEnvironmentVariable(variable);

            // The spec requires absolute paths; relative values must be ignored.
            return !string.IsNullOrWhiteSpace(value) && Path.IsPathRooted(value)
                ? value
                : Path.Combine([home, .. fallback]);
        }

        return new AppPaths(
            ConfigDirectory: Path.Combine(Base("XDG_CONFIG_HOME", ".config"), AppDirectoryName),
            DataDirectory: Path.Combine(Base("XDG_DATA_HOME", ".local", "share"), AppDirectoryName),
            CacheDirectory: Path.Combine(Base("XDG_CACHE_HOME", ".cache"), AppDirectoryName),
            StateDirectory: Path.Combine(Base("XDG_STATE_HOME", ".local", "state"), AppDirectoryName));
    }
}
