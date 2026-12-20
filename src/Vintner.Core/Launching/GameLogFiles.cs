using System.Globalization;
using System.Text;
using Vintner.Core.Installation;

namespace Vintner.Core.Launching;

/// <summary>
/// Log and crash files a game writes itself (docs/modules/05-launch-and-tracking.md §7): many
/// engines keep their call stacks there rather than printing them, e.g. Ren'Py's
/// <c>traceback.txt</c>/<c>errors.txt</c>, Unity's <c>Player.log</c> (in <c>AppData/LocalLow</c>)
/// and crash dumps. After a session, files changed during it are listed in the launch log with
/// the end of the text ones.
/// </summary>
public static class GameLogFiles
{
    public const int MaxFiles = 12;
    public const int TailLines = 80;

    private const int MaxDirectories = 3000;
    private const long MaxTextSize = 64L * 1024 * 1024;

    private static readonly string[] ExactNames = ["traceback.txt", "errors.txt", "log.txt", "output_log.txt", "player.log", "crash.txt", "error.txt"];

    private static readonly string[] SkippedDirectories = ["windows", "Microsoft", "Temp", "Mozilla", "cache", "Cache", "shadercache", ".git"];

    /// <summary>Where to look: the game and working directories, and the prefix's per-user folders.</summary>
    public static IReadOnlyList<(string Path, int Depth)> Roots(LaunchPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var roots = new List<(string, int)> { (plan.InstallDirectory, 3) };
        if (!string.Equals(plan.WorkingDirectory, plan.InstallDirectory, StringComparison.Ordinal))
        {
            roots.Add((plan.WorkingDirectory, 2));
        }

        if (WinePrefix(plan) is { } prefix)
        {
            var users = Path.Combine(prefix, "drive_c", "users");
            if (Directory.Exists(users))
            {
                foreach (var user in Directory.EnumerateDirectories(users))
                {
                    foreach (var folder in new[] { "AppData/Roaming", "AppData/Local", "AppData/LocalLow", "Documents", "Saved Games" })
                    {
                        roots.Add((Path.Combine(user, folder), 3));
                    }
                }
            }
        }

        return roots;
    }

    /// <summary>The Wine prefix the plan runs in (<c>WINEPREFIX</c>, or Proton's <c>pfx</c>).</summary>
    public static string? WinePrefix(LaunchPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.EnvironmentSet.TryGetValue("WINEPREFIX", out var prefix))
        {
            // umu runs Proton, which keeps the Wine prefix in pfx/ under the one it is given.
            var proton = Path.Combine(prefix, "pfx");
            return Directory.Exists(Path.Combine(proton, "drive_c")) ? proton : prefix;
        }

        return plan.EnvironmentSet.TryGetValue("STEAM_COMPAT_DATA_PATH", out var compat) ? Path.Combine(compat, "pfx") : null;
    }

    public static bool IsCandidate(string fileName)
    {
        var name = fileName.ToLowerInvariant();
        return ExactNames.Contains(name)
               || name.EndsWith(".log", StringComparison.Ordinal)
               || name.EndsWith(".dmp", StringComparison.Ordinal)
               || name.EndsWith(".mdmp", StringComparison.Ordinal)
               || (name.Contains("crash", StringComparison.Ordinal) && (name.EndsWith(".txt", StringComparison.Ordinal) || name.EndsWith(".json", StringComparison.Ordinal)));
    }

    /// <summary>Candidate files modified at or after <paramref name="sinceUtc"/>, newest first.</summary>
    public static IReadOnlyList<FileInfo> Find(IEnumerable<(string Path, int Depth)> roots, DateTime sinceUtc, string? exclude = null)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var found = new Dictionary<string, FileInfo>(StringComparer.Ordinal);
        var budget = MaxDirectories;
        foreach (var (root, depth) in roots)
        {
            if (Directory.Exists(root))
            {
                Walk(new DirectoryInfo(root), depth, sinceUtc, exclude, found, ref budget);
            }
        }

        return found.Values.OrderByDescending(f => f.LastWriteTimeUtc).Take(MaxFiles).ToList();
    }

    /// <summary>The section appended to the launch log: the list, then the end of each text file.</summary>
    public static string Format(IReadOnlyList<FileInfo> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var builder = new StringBuilder();
        builder.Append(LaunchLogAnalyzer.GameFilesHeader).Append('\n');
        foreach (var file in files)
        {
            builder.Append(CultureInfo.InvariantCulture, $"  {file.FullName} ({file.Length:N0} bytes)\n");
        }

        foreach (var file in files.Where(f => IsText(f.Name) && f.Length <= MaxTextSize))
        {
            var tail = Tail(file.FullName, TailLines);
            if (tail is null)
            {
                continue;
            }

            builder.Append(CultureInfo.InvariantCulture, $"--- last {TailLines} lines of {file.FullName} ---\n");
            builder.Append(tail.TrimEnd('\n')).Append('\n');
            builder.Append(LaunchLogAnalyzer.GameFileTail).Append(file.Name).Append(" ---\n");
        }

        return builder.ToString();
    }

    private static bool IsText(string name) => !name.EndsWith(".dmp", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".mdmp", StringComparison.OrdinalIgnoreCase);

    /// <summary>The last lines, decoded as UTF-8 or, for Japanese/Chinese games, the code page that fits.</summary>
    private static string? Tail(string path, int count)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            const int window = 256 * 1024;
            var length = (int)Math.Min(stream.Length, window);
            if (Utf16(stream) is { } utf16)
            {
                // Kirikiri's krkr.console.log and other Windows logs: two bytes a character.
                length &= ~1;
                stream.Seek(-length, SeekOrigin.End);
                var chars = new byte[length];
                stream.ReadExactly(chars);
                var decoded = utf16.GetString(chars).TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal);
                var all = decoded.Split('\n');
                return string.Join('\n', (length < stream.Length ? all.Skip(1) : all).TakeLast(count));
            }

            stream.Seek(-length, SeekOrigin.End);
            var bytes = new byte[length];
            stream.ReadExactly(bytes);
            if (length < stream.Length && Array.IndexOf(bytes, (byte)'\n') is var newline and >= 0)
            {
                // Started mid-line (maybe mid-character): begin at the next line.
                bytes = bytes[(newline + 1)..];
            }

            var encoding = FileNameEncoding.Get(FileNameEncoding.Rank([bytes], 1)[0].Name);
            var text = encoding.GetString(bytes).Replace("\r\n", "\n", StringComparison.Ordinal);
            var lines = text.Split('\n');
            return string.Join('\n', lines.TakeLast(count));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// UTF-16 by its byte order mark, or, without one, by the zero bytes every other byte of
    /// mostly-ASCII text has. Null for any other encoding.
    /// </summary>
    internal static Encoding? Utf16(Stream stream)
    {
        stream.Seek(0, SeekOrigin.Begin);
        Span<byte> head = stackalloc byte[512];
        var read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        head = head[..(read & ~1)];
        if (head is [0xFF, 0xFE, ..])
        {
            return Encoding.Unicode;
        }

        if (head is [0xFE, 0xFF, ..])
        {
            return Encoding.BigEndianUnicode;
        }

        if (head.Length < 16)
        {
            return null;
        }

        int evenZeros = 0, oddZeros = 0;
        for (var i = 0; i < head.Length; i += 2)
        {
            evenZeros += head[i] == 0 ? 1 : 0;
            oddZeros += head[i + 1] == 0 ? 1 : 0;
        }

        var pairs = head.Length / 2;
        return oddZeros * 2 > pairs && evenZeros * 8 < pairs ? Encoding.Unicode
            : evenZeros * 2 > pairs && oddZeros * 8 < pairs ? Encoding.BigEndianUnicode
            : null;
    }

    private static void Walk(DirectoryInfo directory, int depth, DateTime sinceUtc, string? exclude, Dictionary<string, FileInfo> found, ref int budget)
    {
        if (budget-- <= 0)
        {
            return;
        }

        try
        {
            foreach (var file in directory.EnumerateFiles())
            {
                if (file.LastWriteTimeUtc >= sinceUtc && IsCandidate(file.Name) && file.FullName != exclude)
                {
                    found.TryAdd(file.FullName, file);
                }
            }

            if (depth <= 0)
            {
                return;
            }

            foreach (var child in directory.EnumerateDirectories())
            {
                if (!SkippedDirectories.Contains(child.Name, StringComparer.OrdinalIgnoreCase) && !child.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    Walk(child, depth - 1, sinceUtc, exclude, found, ref budget);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable folders are skipped.
        }
    }
}
