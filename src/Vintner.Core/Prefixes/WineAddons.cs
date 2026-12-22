using Vintner.Core.Runners;

namespace Vintner.Core.Prefixes;

/// <summary>
/// Mono (.NET) and Gecko (HTML), which Wine offers to download while it creates a prefix when the
/// build does not include them. Few games need them, and Wine asks again when a program does.
/// </summary>
public static class WineAddons
{
    /// <summary><c>WINEDLLOVERRIDES</c> that keeps Wine from asking, or null when there is nothing to ask.</summary>
    public static string? Overrides(Runner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        if (runner.Type != RunnerType.Wine || runner.WineBinary is not { } wine)
        {
            return null;
        }

        var roots = new[] { Path.Combine(Path.GetDirectoryName(wine) ?? "/", "..", "share", "wine"), "/usr/share/wine", "/opt/wine" };
        var missing = new[] { ("mono", "mscoree"), ("gecko", "mshtml") }
            .Where(a => !roots.Any(r => Path.Combine(r, a.Item1) is var folder && Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()))
            .Select(a => a.Item2)
            .ToList();
        return missing.Count == 0 ? null : string.Join(',', missing) + "=";
    }
}
