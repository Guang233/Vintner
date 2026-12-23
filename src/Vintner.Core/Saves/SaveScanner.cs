namespace Vintner.Core.Saves;

/// <summary>
/// Finds where a game saves by looking at what changed while it ran
/// (docs/modules/10-saves.md §2). Works for games no database knows.
/// </summary>
public static class SaveScanner
{
    /// <summary>More than this is hardly save data: offered, but not recommended.</summary>
    public const long LargeBytes = 200L << 20;

    private const int MaxEntries = 300_000;

    private static readonly string[] UserFolders = ["Documents", "Saved Games", "AppData/Roaming", "AppData/Local", "AppData/LocalLow"];

    private static readonly string[] SkippedDirectories =
        ["Temp", "Microsoft", "log", "logs", "D3DSCache", "INetCache", "CrashDumps", "Crashpad", "NVIDIA", "NVIDIA Corporation"];

    private static readonly string[] SkippedExtensions =
        [".log", ".tmp", ".dmp", ".mdmp", ".lock", ".pid", ".lnk", ".dxvk-cache", ".foz", ".reg"];

    private static readonly string[] SkippedFiles = ["desktop.ini", "thumbs.db", "vkd3d-proton.cache", "vkd3d-proton.cache.write"];

    private static readonly string[] ConfigurationExtensions = [".ini", ".cfg", ".conf", ".config", ".xml"];

    public static IReadOnlyList<SaveCandidate> Scan(SaveRoots roots, DateTimeOffset since, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var changed = new List<(SaveLocation Location, string File)>();
        var budget = MaxEntries;

        void Collect(SaveRoot root, string rootPath, string folder, bool recurse)
        {
            var directory = folder.Length == 0 ? rootPath : Path.Combine(rootPath, folder);
            foreach (var file in Changed(directory, since.UtcDateTime, recurse, isBase: true, ref budget, cancellationToken))
            {
                if (root == SaveRoot.User && roots.Game.Length > 0 && SaveRoots.IsInside(file, roots.Game))
                {
                    continue;
                }

                var below = SaveRoots.Relative(directory, Path.GetDirectoryName(file)!);
                changed.Add((below.Length == 0
                    ? new SaveLocation(root, folder, SaveRoots.PatternOf(Path.GetFileName(file)))
                    : new SaveLocation(root, folder.Length == 0 ? below : $"{folder}/{below}"), file));
            }
        }

        if (Directory.Exists(roots.Game))
        {
            Collect(SaveRoot.Game, roots.Game, string.Empty, recurse: true);
        }

        // The real home directory belongs to every program: only a prefix is searched.
        if (roots is { InPrefix: true, User: { } user })
        {
            Collect(SaveRoot.User, user, string.Empty, recurse: false);
            foreach (var folder in UserFolders)
            {
                Collect(SaveRoot.User, user, folder, recurse: true);
            }
        }

        var locations = Merge(changed.Select(c => c.Location).Distinct().ToList());
        IReadOnlyList<SaveCandidate> registry = roots.RegistryFile is { } file ? SaveRegistry.Scan(file, since) : [];
        return [.. locations.Select(l => new SaveCandidate(
            l,
            roots.Files(l).Sum(f => new FileInfo(f.HostPath).Length) <= LargeBytes
            && changed.Any(c => roots.Covers(l, c.File) && !ConfigurationExtensions.Contains(Path.GetExtension(c.File), StringComparer.OrdinalIgnoreCase)))), .. registry];
    }

    /// <summary>Drops folders inside other ones, and joins three or more siblings (a folder per slot) to their parent.</summary>
    internal static IReadOnlyList<SaveLocation> Merge(IReadOnlyList<SaveLocation> locations)
    {
        var folders = locations.Where(l => l.Pattern is null).ToList();
        var parents = folders
            .Select(l => l with { Path = Parent(l.Path) })
            .Where(p => p.Path.Length > 0 && !(p.Root == SaveRoot.User && (UserFolders.Contains(p.Path, StringComparer.Ordinal) || p.Path == "AppData")))
            .GroupBy(p => p)
            .Where(g => g.Count() >= 3)
            .Select(g => g.Key);
        folders = [.. folders.Concat(parents).Distinct()];
        return
        [
            .. locations.Where(l => l.Pattern is not null),
            .. folders
                .Where(l => !folders.Any(o => o.Root == l.Root && l.Path.StartsWith(o.Path + "/", StringComparison.Ordinal)))
                .OrderBy(l => l.Root).ThenBy(l => l.Path, StringComparer.Ordinal),
        ];
    }

    private static string Parent(string path) => path.LastIndexOf('/') is var i and > 0 ? path[..i] : string.Empty;

    private static List<string> Changed(string directory, DateTime since, bool recurse, bool isBase, ref int budget, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var found = new List<string>();
        var info = new DirectoryInfo(directory);

        // Plain Wine links Documents to the real one: such a base is followed, links below it are not.
        if (!info.Exists || (!isBase && info.LinkTarget is not null))
        {
            return found;
        }

        try
        {
            foreach (var entry in info.EnumerateFileSystemInfos())
            {
                if (--budget <= 0)
                {
                    break;
                }

                if (entry is DirectoryInfo child)
                {
                    if (recurse && !SkippedDirectories.Contains(child.Name, StringComparer.OrdinalIgnoreCase)
                                && !child.Name.Contains("cache", StringComparison.OrdinalIgnoreCase))
                    {
                        found.AddRange(Changed(child.FullName, since, recurse, isBase: false, ref budget, cancellationToken));
                    }
                }
                else if (entry.LinkTarget is null && entry.LastWriteTimeUtc >= since
                                                  && !SkippedExtensions.Contains(entry.Extension, StringComparer.OrdinalIgnoreCase)
                                                  && !SkippedFiles.Contains(entry.Name, StringComparer.OrdinalIgnoreCase))
                {
                    found.Add(entry.FullName);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable folders hold no saves of this game.
        }

        return found;
    }
}
