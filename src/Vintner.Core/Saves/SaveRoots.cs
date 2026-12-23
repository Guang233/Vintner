using System.Text.RegularExpressions;

namespace Vintner.Core.Saves;

/// <summary>A file of a save location.</summary>
/// <param name="Relative">Path in the location, with <c>/</c> separators.</param>
public sealed record SaveFile(string HostPath, string Relative);

/// <summary>Where a game's <see cref="SaveRoot"/>s are on this computer.</summary>
/// <param name="User">Null when there is none yet (the prefix was never created).</param>
/// <param name="InPrefix">Whether <paramref name="User"/> is in a Wine prefix rather than the real home directory.</param>
public sealed partial record SaveRoots(string Game, string? User, bool InPrefix)
{
    /// <summary>The prefix's <c>user.reg</c>; null without a prefix.</summary>
    public string? RegistryFile { get; init; }

    internal static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>The directory of a location, or null when its root does not exist or the path leaves it.</summary>
    public string? Resolve(SaveLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        if (location.Root == SaveRoot.Registry)
        {
            return null; // not a directory
        }

        if (location.Root == SaveRoot.Absolute)
        {
            return Path.IsPathFullyQualified(location.Path) ? Path.GetFullPath(location.Path) : null;
        }

        return (location.Root == SaveRoot.Game ? Game : User) is { Length: > 0 } root ? Inside(root, location.Path) : null;
    }

    /// <summary>The relative path below <paramref name="root"/>; null when it would leave it.</summary>
    internal static string? Inside(string root, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(root, relative));
        return IsInside(full, root) ? full : null;
    }

    internal static bool IsInside(string path, string directory)
    {
        var parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var child = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return child.Equals(parent, PathComparison)
               || child.StartsWith(Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar, PathComparison);
    }

    /// <summary>The location for a folder, relative to the game or the user directory when it is in one.</summary>
    public SaveLocation Locate(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        if (Game.Length > 0 && IsInside(directory, Game))
        {
            return new SaveLocation(SaveRoot.Game, Relative(Game, directory));
        }

        return User is not null && IsInside(directory, User)
            ? new SaveLocation(SaveRoot.User, Relative(User, directory))
            : new SaveLocation(SaveRoot.Absolute, Path.GetFullPath(directory));
    }

    /// <summary>The files of a location; symbolic links in it are not followed.</summary>
    public IReadOnlyList<SaveFile> Files(SaveLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        if (Resolve(location) is not { } directory || !Directory.Exists(directory))
        {
            return [];
        }

        return [.. Directory.EnumerateFiles(directory, "*", new EnumerationOptions
        {
            RecurseSubdirectories = location.Pattern is null,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        })
            .Where(f => location.Pattern is null || Matches(location.Pattern, f))
            .Select(f => new SaveFile(f, Relative(directory, f)))
            .OrderBy(f => f.Relative, StringComparer.Ordinal)];
    }

    /// <summary>Whether a file at <paramref name="hostPath"/> belongs to a location.</summary>
    public bool Covers(SaveLocation location, string hostPath)
    {
        ArgumentNullException.ThrowIfNull(location);
        ArgumentNullException.ThrowIfNull(hostPath);
        return Resolve(location) is { } directory
               && (location.Pattern is null
                   ? IsInside(hostPath, directory)
                   : string.Equals(Path.GetDirectoryName(hostPath), Path.TrimEndingDirectorySeparator(directory), PathComparison)
                     && Matches(location.Pattern, hostPath));
    }

    /// <summary>Whether a location is all of the game or the user directory, which hold much more than saves.</summary>
    internal bool IsWholeRoot(SaveLocation location) =>
        location is { Pattern: null } && Resolve(location) is { } directory
        && new[] { Game, User }.Any(root => root is { Length: > 0 } && IsInside(root, directory));

    /// <summary>The pattern a file name belongs to: every number becomes a <c>*</c>.</summary>
    internal static string PatternOf(string fileName) => Digits().Replace(fileName, "*");

    /// <summary>A <c>*</c> only stands for a number: <c>*.dat</c> from "1.dat" must not take in the game's own data.dat.</summary>
    private static bool Matches(string pattern, string path) => string.Equals(PatternOf(Path.GetFileName(path)), pattern, PathComparison);

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    internal static string Relative(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
        return relative == "." ? string.Empty : relative;
    }
}
