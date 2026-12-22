namespace Vintner.Core.Launching;

/// <summary>
/// An ASCII-only path to a game whose folder has other characters in its name
/// (docs/modules/05-launch-and-tracking.md §2.5). Loaders of translation patches put the full path of
/// their DLL, in the Windows code page, into the import table of the game; Windows understands that,
/// Wine only finds ASCII names there. The alias is a symbolic link in Vintner's data directory:
/// nothing in the game's folder changes.
/// </summary>
public static class PathAlias
{
    public static bool IsNeeded(string path) => !System.Text.Ascii.IsValid(path);

    /// <summary>
    /// Creates (or updates) the link and returns the plan with its paths going through it;
    /// null when that cannot give an ASCII path.
    /// </summary>
    /// <param name="root">Directory of the links.</param>
    /// <exception cref="IOException">The link could not be created.</exception>
    public static LaunchPlan? Apply(LaunchPlan plan, string root)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var link = Path.Combine(root, plan.GameId.ToString("N"));
        if (IsNeeded(link))
        {
            return null;
        }

        // The whole folder when possible (games refer to "..\"), otherwise the program's own.
        var target = Path.TrimEndingDirectorySeparator(plan.InstallDirectory);
        if (Map(plan.ExecutablePath, target, link) is not { } executable || IsNeeded(executable))
        {
            target = Path.GetDirectoryName(plan.ExecutablePath)!;
            executable = Path.Combine(link, Path.GetFileName(plan.ExecutablePath));
            if (IsNeeded(executable))
            {
                return null;
            }
        }

        Directory.CreateDirectory(root);
        RemoveDangling(root);
        var existing = new DirectoryInfo(link);
        if (existing.LinkTarget != target)
        {
            if (existing.LinkTarget is not null)
            {
                existing.Delete(); // only the link
            }

            Directory.CreateSymbolicLink(link, target);
        }

        return plan with
        {
            Command = [.. plan.Command.Select(part => part == plan.ExecutablePath ? executable : part)],
            WorkingDirectory = Map(plan.WorkingDirectory, target, link) ?? plan.WorkingDirectory,
            Notes = [.. plan.Notes, $"Path:      started through {link}, a link to {target}: programs that cannot handle its characters work this way"],
        };
    }

    private static string? Map(string path, string target, string link) =>
        path == target ? link
        : path.StartsWith(target + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? link + path[target.Length..]
        : null;

    /// <summary>Links of games that were removed or moved; a link comes back with the next start.</summary>
    private static void RemoveDangling(string root)
    {
        foreach (var entry in new DirectoryInfo(root).EnumerateFileSystemInfos())
        {
            if (entry.LinkTarget is { } target && !Directory.Exists(target))
            {
                entry.Delete();
            }
        }
    }
}
