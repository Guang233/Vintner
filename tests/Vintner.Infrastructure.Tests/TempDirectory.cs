using Vintner.Core.Platform;

namespace Vintner.Infrastructure.Tests;

/// <summary>A unique temporary directory deleted on dispose, with <see cref="IAppPaths"/> inside it.</summary>
internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vintner-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
        Paths = new AppPaths(
            System.IO.Path.Combine(Path, "config"),
            System.IO.Path.Combine(Path, "data"),
            System.IO.Path.Combine(Path, "cache"),
            System.IO.Path.Combine(Path, "state"));
    }

    public string Path { get; }

    public IAppPaths Paths { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // Best effort; SQLite may briefly hold a handle on some platforms.
        }
    }
}
