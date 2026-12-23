using Vintner.Core.Games;
using Vintner.Core.Launching;

namespace Vintner.Core.Library;

/// <summary>Follows a game whose folder was moved or renamed outside Vintner (docs/modules/01-library.md §8).</summary>
public static class GameFolder
{
    private const int MaxFolders = 5000;

    /// <summary>
    /// The game's folder as the user picked it, or one or two levels above or below, wherever the main
    /// program is; null when it is in none of them, or in several that could be meant.
    /// </summary>
    public static string? Find(Game game, string picked)
    {
        ArgumentNullException.ThrowIfNull(game);
        picked = Path.TrimEndingDirectorySeparator(Path.GetFullPath(picked));
        if (MainProgram(game) is not { } program)
        {
            return null;
        }

        bool Holds(string directory) => File.Exists(Path.Combine(directory, program));
        var parent = Path.GetDirectoryName(picked);
        if (new[] { picked, parent, parent is null ? null : Path.GetDirectoryName(parent) }.FirstOrDefault(d => d is not null && Holds(d)) is { } found)
        {
            return found;
        }

        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true };
        var below = Directory.Exists(picked) ? Directory.EnumerateDirectories(picked, "*", options).Take(MaxFolders).Where(Holds).ToList() : [];

        // Several games with a "Game.exe" in the folder of all games: the old name tells which.
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(game.InstallDirectory));
        return below.Count == 1 ? below[0] : below.Where(d => Path.GetFileName(d) == name).ToList() is [var same] ? same : null;
    }

    /// <summary>Path of the main program in the game's folder; null when it is somewhere else.</summary>
    public static string? MainProgram(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.DefaultProfile?.Executable is not { Length: > 0 } executable)
        {
            return null;
        }

        var relative = Path.GetRelativePath(game.InstallDirectory, Path.Combine(game.InstallDirectory, executable));
        return relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(relative) ? null : relative;
    }

    /// <summary>Rewrites every path of the game below <paramref name="from"/>.</summary>
    public static void Follow(Game game, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(game);
        PathMapping[] mapping = [new(from, to)];
        string Map(string path) => Path.IsPathRooted(path) ? PathRemap.Apply(path, mapping) : path;
        LaunchSettings MapSettings(LaunchSettings launch) =>
            launch.WorkingDirectory is { } directory ? launch with { WorkingDirectory = Map(directory) } : launch;

        game.InstallDirectory = Map(game.InstallDirectory);
        game.Settings = MapSettings(game.Settings);
        foreach (var profile in game.LaunchProfiles)
        {
            profile.Executable = Map(profile.Executable);
            profile.Settings = MapSettings(profile.Settings);
        }
    }
}
