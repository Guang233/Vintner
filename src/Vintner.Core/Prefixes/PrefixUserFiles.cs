using System.Globalization;

namespace Vintner.Core.Prefixes;

/// <summary>What <see cref="PrefixUserFiles.Copy"/> did.</summary>
/// <param name="Replaced">Older files moved to <paramref name="ReplacedDirectory"/> before the newer one took their place.</param>
/// <param name="Kept">Files left alone because the target is as new or newer, or lies outside the prefix.</param>
public sealed record UserFilesResult(int Copied, int Replaced, int Kept, string? ReplacedDirectory);

/// <summary>
/// Copies what programs keep in the Windows user folders (saves, settings) from one prefix to another
/// (docs/modules/03-prefix.md §3.2). The source is only read.
/// </summary>
public static class PrefixUserFiles
{
    /// <summary>Folder in the target prefix that keeps files a newer one replaced.</summary>
    public const string ReplacedFolder = "vintner-replaced";

    /// <summary>Folders that Windows itself fills; they belong to the prefix they are in.</summary>
    private static readonly string[] Skipped =
        ["AppData/Local/Temp", "AppData/Local/Microsoft", "AppData/LocalLow/Microsoft", "AppData/Roaming/Microsoft", "Temp"];

    /// <param name="from">Prefix directory (<see cref="Prefix.Path"/>).</param>
    /// <param name="to">Prefix directory; it must be initialized.</param>
    public static UserFilesResult Copy(string from, string to, DateTimeOffset now, Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        var (sourceDrive, targetDrive) = (PrefixLayout.DriveC(from), PrefixLayout.DriveC(to));
        if (sourceDrive is null || targetDrive is null)
        {
            return new UserFilesResult(0, 0, 0, null);
        }

        var replacedDirectory = Path.Combine(
            Path.GetFullPath(to), ReplacedFolder, now.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        var (copied, replaced, kept) = (0, 0, 0);
        foreach (var (source, target) in Folders(sourceDrive, targetDrive))
        {
            foreach (var file in Files(source).Concat(LinkedFiles(source, target)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var relative = Path.GetRelativePath(source, file);
                var destination = Path.Combine(target, relative);
                if (File.Exists(destination))
                {
                    // Wine links Documents and others to the real home directory: files there are the
                    // user's own and are never replaced.
                    if (File.GetLastWriteTimeUtc(destination) >= File.GetLastWriteTimeUtc(file) || LeavesThroughLink(target, relative))
                    {
                        kept++;
                        continue;
                    }

                    var backup = Path.Combine(replacedDirectory, Path.GetFileName(target), relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    File.Move(destination, backup);
                    replaced++;
                    log?.Invoke($"Replaced (older file kept at {backup}): {destination}");
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    copied++;
                    log?.Invoke($"{file} → {destination}");
                }

                File.Copy(file, destination);
            }
        }

        return new UserFilesResult(copied, replaced, kept, replaced > 0 ? replacedDirectory : null);
    }

    private static IEnumerable<(string Source, string Target)> Folders(string sourceDrive, string targetDrive)
    {
        if (PrefixLayout.UserDirectory(sourceDrive) is { } source)
        {
            yield return (source, PrefixLayout.UserDirectory(targetDrive) ?? Path.Combine(targetDrive, "users", Path.GetFileName(source)));
        }

        var shared = Path.Combine(sourceDrive, "users", "Public");
        if (Directory.Exists(shared))
        {
            yield return (shared, Path.Combine(targetDrive, "users", "Public"));
        }
    }

    /// <summary>The files below a user folder; symbolic links are not followed.</summary>
    private static List<string> Files(string root) =>
        [.. Directory.EnumerateFiles(root, "*", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        })
            .Where(f => Path.GetRelativePath(root, f) is var relative
                        && !Skipped.Any(s => relative.StartsWith(s + "/", StringComparison.OrdinalIgnoreCase)))
            .Order(StringComparer.Ordinal)];

    /// <summary>
    /// Wine links Documents and others to the real home directory, which holds far more than this
    /// game's files: only what the other prefix has too, by file or folder name, comes from there.
    /// </summary>
    private static IEnumerable<string> LinkedFiles(string source, string target)
    {
        foreach (var link in Directory.EnumerateDirectories(source).Where(d => new DirectoryInfo(d).LinkTarget is not null))
        {
            var known = new DirectoryInfo(Path.Combine(target, Path.GetFileName(link)));
            if (!known.Exists || known.LinkTarget is not null)
            {
                continue;
            }

            foreach (var entry in known.EnumerateFileSystemInfos().Where(e => e.LinkTarget is null))
            {
                var linked = Path.Combine(link, entry.Name);
                if (entry is FileInfo && File.Exists(linked))
                {
                    yield return linked;
                }
                else if (entry is DirectoryInfo && Directory.Exists(linked) && new DirectoryInfo(linked).LinkTarget is null)
                {
                    foreach (var file in Files(linked))
                    {
                        yield return file;
                    }
                }
            }
        }
    }

    private static bool LeavesThroughLink(string root, string relative)
    {
        var path = root;
        foreach (var part in relative.Split(Path.DirectorySeparatorChar))
        {
            path = Path.Combine(path, part);
            if (new FileInfo(path).LinkTarget is not null)
            {
                return true;
            }
        }

        return false;
    }
}
