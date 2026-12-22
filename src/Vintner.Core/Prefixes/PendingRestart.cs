namespace Vintner.Core.Prefixes;

/// <summary>
/// Finds work an installer left for the next Windows start (docs/modules/04-installation.md §3.3):
/// files to replace, and programs to run once, such as the second half of a setup. The exit code
/// does not tell: 3010 (restart required) arrives as 194, and most installers do not use it.
/// </summary>
public static class PendingRestart
{
    private const string SessionManager = @"\\Control\\Session Manager]";
    private const string RunOnce = @"\\CurrentVersion\\RunOnce]";
    private const string RunServicesOnce = @"\\CurrentVersion\\RunServicesOnce]";

    /// <param name="winePrefix">The directory with <c>drive_c</c> and the registry files.</param>
    /// <returns>What is waiting, for the log; empty when no restart is needed.</returns>
    public static IReadOnlyList<string> Find(string winePrefix)
    {
        ArgumentNullException.ThrowIfNull(winePrefix);
        var found = new List<string>();
        if (File.Exists(Path.Combine(winePrefix, "drive_c", "windows", "wininit.ini")))
        {
            found.Add("wininit.ini");
        }

        foreach (var file in new[] { "system.reg", "user.reg" })
        {
            var path = Path.Combine(winePrefix, file);
            if (File.Exists(path))
            {
                found.AddRange(FindInRegistry(File.ReadLines(path)));
            }
        }

        return found;
    }

    internal static IEnumerable<string> FindInRegistry(IEnumerable<string> lines)
    {
        var renames = false;
        var once = false;
        foreach (var line in lines)
        {
            if (line.StartsWith('['))
            {
                // "[Software\\Microsoft\\Windows\\CurrentVersion\\RunOnce] 1797909556"
                bool Is(string key) => line.Contains(key, StringComparison.OrdinalIgnoreCase);
                renames = Is(SessionManager);
                once = Is(RunOnce) || Is(RunServicesOnce);
            }
            else if (renames && line.StartsWith("\"PendingFileRenameOperations\"=", StringComparison.OrdinalIgnoreCase)
                             && !line.EndsWith(":\"\"", StringComparison.Ordinal))
            {
                yield return "PendingFileRenameOperations";
            }
            else if (once && line.StartsWith('"'))
            {
                yield return "RunOnce " + line;
            }
        }
    }
}
