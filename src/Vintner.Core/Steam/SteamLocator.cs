namespace Vintner.Core.Steam;

/// <summary>Finds Steam installations and their library folders (docs/modules/07-steam.md).</summary>
public static class SteamLocator
{
    /// <summary>Candidate Steam roots on Linux, native install first, then Flatpak.</summary>
    public static IEnumerable<string> LinuxRootCandidates(string home)
    {
        yield return Path.Combine(home, ".steam", "root");
        yield return Path.Combine(home, ".steam", "steam");
        yield return Path.Combine(home, ".local", "share", "Steam");
        yield return Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam");
        yield return Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", "data", "Steam");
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
