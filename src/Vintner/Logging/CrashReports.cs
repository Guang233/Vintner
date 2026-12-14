using System.Globalization;
using System.Text;
using Vintner.Core.Diagnostics;
using Vintner.Core.Platform;

namespace Vintner.Logging;

/// <summary>
/// Crash reports (like Android's tombstones, docs/02-architecture.md §6.2): when Vintner dies from
/// an unhandled exception, <c>&lt;logs&gt;/crashes/crash-yyyyMMdd-HHmmss.txt</c> gets the exception
/// with its full stack trace, system facts and the recent log, including entries below the log level.
/// </summary>
public static class CrashReports
{
    public const int Retained = 20;
    public const int RecentEntries = 300;

    public static string DirectoryOf(IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return Path.Combine(paths.LogsDirectory, "crashes");
    }

    /// <returns>The report path, or null when it could not be written.</returns>
    public static string? Write(IAppPaths paths, Exception exception, string origin, IReadOnlyList<LogLine> recent, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(recent);
        var time = now ?? DateTimeOffset.Now;
        var builder = new StringBuilder();
        builder.Append("Vintner crash report\n");
        builder.Append(CultureInfo.InvariantCulture, $"Time:   {time:yyyy-MM-dd HH:mm:ss zzz}\n");
        builder.Append(CultureInfo.InvariantCulture, $"Origin: {origin}\n");
        builder.Append(CultureInfo.InvariantCulture, $"System: {SystemInfo.Summary()}\n");
        builder.Append(CultureInfo.InvariantCulture, $"Thread: {Environment.CurrentManagedThreadId} {Thread.CurrentThread.Name}\n\n");
        builder.Append("Exception (newest call first):\n");
        builder.Append(exception).Append("\n\n");
        builder.Append(CultureInfo.InvariantCulture, $"Recent log, all levels from Debug, oldest first ({Math.Min(recent.Count, RecentEntries)} entries):\n");
        foreach (var line in recent.TakeLast(RecentEntries))
        {
            builder.Append(line.Format()).Append('\n');
        }

        try
        {
            var directory = DirectoryOf(paths);
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, $"crash-{time.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.txt");
            File.WriteAllText(path, SecretRedactor.Redact(builder.ToString()));
            foreach (var old in List(paths).Skip(Retained))
            {
                old.Delete();
            }

            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Reports, newest first.</summary>
    public static IReadOnlyList<FileInfo> List(IAppPaths paths)
    {
        var directory = DirectoryOf(paths);
        return Directory.Exists(directory)
            ? new DirectoryInfo(directory).EnumerateFiles("crash-*.txt").OrderByDescending(f => f.Name, StringComparer.Ordinal).ToList()
            : [];
    }

    /// <summary>The newest report written after <paramref name="since"/>, if any.</summary>
    public static FileInfo? Since(IAppPaths paths, DateTime sinceUtc) =>
        List(paths).FirstOrDefault(f => f.LastWriteTimeUtc >= sinceUtc);
}
