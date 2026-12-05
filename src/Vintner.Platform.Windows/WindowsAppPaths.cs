using System.Runtime.Versioning;
using Vintner.Core.Platform;

namespace Vintner.Platform.Windows;

/// <summary>
/// Resolves Vintner directories on Windows: <c>%LOCALAPPDATA%\Vintner</c>, or
/// <c>&lt;exe dir&gt;\UserData</c> in portable mode (a <c>portable.txt</c> file next to the executable).
/// </summary>
public static class WindowsAppPaths
{
    public const string AppDirectoryName = "Vintner";
    public const string PortableMarkerFileName = "portable.txt";

    [SupportedOSPlatform("windows")]
    public static AppPaths Resolve() =>
        Resolve(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            AppContext.BaseDirectory,
            File.Exists);

    public static AppPaths Resolve(string localAppData, string executableDirectory, Func<string, bool> fileExists)
    {
        var root = IsPortable(executableDirectory, fileExists)
            ? Path.Combine(executableDirectory, "UserData")
            : Path.Combine(localAppData, AppDirectoryName);

        return new AppPaths(
            ConfigDirectory: Path.Combine(root, "config"),
            DataDirectory: Path.Combine(root, "data"),
            CacheDirectory: Path.Combine(root, "cache"),
            StateDirectory: Path.Combine(root, "state"));
    }

    public static bool IsPortable(string executableDirectory, Func<string, bool> fileExists) =>
        fileExists(Path.Combine(executableDirectory, PortableMarkerFileName));
}
