namespace Vintner.Core.Steam;

/// <summary>How Steam was installed; decides the launch command (docs/modules/05-launch-and-tracking.md §5.1).</summary>
public enum SteamInstallKind
{
    Native,
    Flatpak,
    Snap,
    Windows,
}

/// <summary>A Steam installation root.</summary>
public sealed record SteamInstall(string Root, SteamInstallKind Kind);

/// <summary>Finds Steam installations and their library folders (docs/modules/07-steam.md §1).</summary>
public static class SteamLocator
{
    public const string FlatpakId = "com.valvesoftware.Steam";

    /// <summary>Candidate Steam roots on Linux, native install first, then Flatpak and Snap.</summary>
    public static IEnumerable<string> LinuxRootCandidates(string home)
    {
        yield return Path.Combine(home, ".steam", "root");
        yield return Path.Combine(home, ".steam", "steam");
        yield return Path.Combine(home, ".local", "share", "Steam");
        yield return Path.Combine(home, ".steam", "debian-installation");
        yield return Path.Combine(home, ".var", "app", FlatpakId, ".local", "share", "Steam");
        yield return Path.Combine(home, ".var", "app", FlatpakId, "data", "Steam");
        yield return Path.Combine(home, "snap", "steam", "common", ".local", "share", "Steam");
    }

    /// <summary>Existing Steam roots (directories containing <c>steamapps</c>), deduplicated by real path.</summary>
    public static IReadOnlyList<string> FindRoots(IEnumerable<string> candidates)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var roots = new List<string>();
        foreach (var candidate in candidates)
        {
            if (!Directory.Exists(Path.Combine(candidate, "steamapps")))
            {
                continue;
            }

            if (seen.Add(RealPath(candidate)))
            {
                roots.Add(candidate);
            }
        }

        return roots;
    }

    /// <summary>
    /// Steam installations: the user-specified root first, then the detected ones. On Windows the
    /// candidates come from the registry (see the platform layer).
    /// </summary>
    public static IReadOnlyList<SteamInstall> FindInstalls(IEnumerable<string> candidates, bool isWindows) =>
        FindRoots(candidates).Select(root => new SteamInstall(root, isWindows ? SteamInstallKind.Windows : DetectKind(root))).ToList();

    public static SteamInstallKind DetectKind(string root)
    {
        var real = RealPath(root).Replace('\\', '/');
        if (real.Contains("/.var/app/" + FlatpakId + "/", StringComparison.Ordinal))
        {
            return SteamInstallKind.Flatpak;
        }

        return real.Contains("/snap/steam/", StringComparison.Ordinal) ? SteamInstallKind.Snap : SteamInstallKind.Native;
    }

    /// <summary>Library folders listed in <c>steamapps/libraryfolders.vdf</c>, including the root itself.</summary>
    public static IReadOnlyList<string> LibraryFolders(string steamRoot)
    {
        var folders = new List<string> { steamRoot };
        var vdf = KeyValues.TryParseFile(Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf"));
        var list = vdf?["libraryfolders"];
        if (list is not null)
        {
            foreach (var entry in list.Children)
            {
                if (entry.GetString("path") is { Length: > 0 } path && Directory.Exists(path))
                {
                    folders.Add(path);
                }
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        return folders.Where(f => seen.Add(RealPath(f))).ToList();
    }

    /// <summary>Resolves symbolic links in the path itself (best effort).</summary>
    public static string RealPath(string path)
    {
        try
        {
            var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
            var info = new DirectoryInfo(full);
            var target = info.LinkTarget is null ? null : info.ResolveLinkTarget(returnFinalTarget: true);
            return target?.FullName.TrimEnd(Path.DirectorySeparatorChar) ?? full;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return path;
        }
    }
}
