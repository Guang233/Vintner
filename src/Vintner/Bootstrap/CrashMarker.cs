using System.Globalization;
using Vintner.Core.Platform;

namespace Vintner.Bootstrap;

/// <summary>
/// A file that exists while Vintner runs: still present at the next start means the previous
/// run ended abnormally (crash, kill, power loss), which the user is told about.
/// </summary>
internal sealed class CrashMarker(IAppPaths paths)
{
    private string Path => System.IO.Path.Combine(paths.StateDirectory, "running");

    /// <summary>Marks this run; returns when the previous run started if it did not end cleanly.</summary>
    public DateTime? Begin()
    {
        DateTime? previous = File.Exists(Path) ? File.GetLastWriteTimeUtc(Path) : null;
        try
        {
            Directory.CreateDirectory(paths.StateDirectory);
            File.WriteAllText(Path, string.Create(CultureInfo.InvariantCulture, $"{Environment.ProcessId} {DateTimeOffset.UtcNow:O}"));
        }
        catch (IOException)
        {
            // Not worth failing the start for.
        }

        return previous;
    }

    public void End()
    {
        try
        {
            File.Delete(Path);
        }
        catch (IOException)
        {
            // Best effort.
        }
    }
}
