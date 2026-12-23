using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Vintner.Core.Platform;

namespace Vintner.Core.Launching;

public sealed record LaunchLogInfo(string Path, DateTimeOffset CreatedAt, long Size);

/// <summary>
/// Per-launch log files: <c>&lt;state&gt;/logs/games/&lt;gameId&gt;/&lt;timestamp&gt;.log</c>
/// (docs/modules/05-launch-and-tracking.md §7). The game's stdout/stderr is appended
/// to the same file by the platform launcher.
/// </summary>
public sealed partial class LaunchLogStore(IAppPaths paths, TimeProvider timeProvider)
{
    public const int KeepPerGame = 10;

    public string DirectoryFor(Guid gameId) => Path.Combine(paths.LogsDirectory, "games", gameId.ToString("N"));

    /// <summary>Creates the log file with a header describing the launch and returns its path.</summary>
    public string Create(LaunchPlan plan, Guid sessionId)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var directory = DirectoryFor(plan.GameId);
        Directory.CreateDirectory(directory);
        var now = timeProvider.GetLocalNow();
        var path = Path.Combine(directory, now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".log");
        if (File.Exists(path))
        {
            path = Path.Combine(directory, now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".log");
        }

        var builder = new StringBuilder();
        builder.AppendLine("=== Vintner launch log ===");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Time:      {now:O}");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Game:      {plan.GameTitle} ({plan.GameId:N})");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Profile:   {plan.ProfileId:N}");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Session:   {sessionId:N}");
        builder.AppendLine(CultureInfo.InvariantCulture, $"System:    {Diagnostics.SystemInfo.Summary()}");
        foreach (var line in Diagnostics.GraphicsInfo.Lines)
        {
            builder.AppendLine(line);
        }

        if (plan.SteamAppId is { } appId)
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"Steam:     started through Steam (app {appId}); the game's output goes to Steam, not to this log.");
            builder.AppendLine("           For Proton logs add PROTON_LOG=1 %command% to the game's launch options in Steam (written to ~/steam-<appid>.log).");
        }
        foreach (var note in plan.Notes)
        {
            builder.AppendLine(note);
        }

        builder.AppendLine(CultureInfo.InvariantCulture, $"Directory: {plan.WorkingDirectory}");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Command:   {ShellWords.Join(plan.Command)}");
        if (plan.EnvironmentSet.Count > 0 || plan.EnvironmentRemove.Count > 0)
        {
            builder.AppendLine("Environment (non-inherited):");
            foreach (var (name, value) in plan.EnvironmentSet.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                builder.AppendLine(CultureInfo.InvariantCulture, $"  {name}={Mask(name, value)}");
            }

            foreach (var name in plan.EnvironmentRemove.Order(StringComparer.Ordinal))
            {
                builder.AppendLine(CultureInfo.InvariantCulture, $"  -{name}");
            }
        }

        builder.AppendLine("=== Output ===");
        File.WriteAllText(path, builder.ToString());
        return path;
    }

    /// <summary>
    /// The log for <see cref="LaunchLogAnalyzer"/>; for very large (debug) logs only the start
    /// (missing DLLs show up there) and the end (the crash).
    /// </summary>
    public static string ReadForAnalysis(string path)
    {
        const int head = 4 << 20;
        const int tail = 16 << 20;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length <= head + tail)
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        var start = new byte[head];
        stream.ReadExactly(start);
        stream.Seek(-tail, SeekOrigin.End);
        var end = new byte[tail];
        stream.ReadExactly(end);
        return Encoding.UTF8.GetString(start) + "\n[… middle of the log skipped …]\n" + Encoding.UTF8.GetString(end);
    }

    public static void Append(string path, string text)
    {
        try
        {
            File.AppendAllText(path, text.EndsWith('\n') ? text : text + Environment.NewLine);
        }
        catch (IOException)
        {
            // Logging must never break a launch.
        }
    }

    public IReadOnlyList<LaunchLogInfo> List(Guid gameId)
    {
        var directory = DirectoryFor(gameId);
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return new DirectoryInfo(directory).GetFiles("*.log")
            .OrderByDescending(f => f.Name, StringComparer.Ordinal)
            .Select(f => new LaunchLogInfo(f.FullName, StartOf(f), f.Length))
            .ToList();
    }

    /// <summary>The start of the launch, which the name carries; the file's own times change when it is copied or restored.</summary>
    private DateTimeOffset StartOf(FileInfo file)
    {
        const string format = "yyyyMMdd-HHmmss";
        if (file.Name.Length < format.Length
            || !DateTime.TryParseExact(file.Name.AsSpan(0, format.Length), format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            return new DateTimeOffset(file.CreationTimeUtc, TimeSpan.Zero);
        }

        return new DateTimeOffset(local, timeProvider.LocalTimeZone.GetUtcOffset(local));
    }

    public void Prune(Guid gameId, int keep = KeepPerGame)
    {
        var logs = List(gameId);
        if (logs.Count <= keep)
        {
            return;
        }

        // After many failures in a row the last good one still tells which runner worked.
        var good = logs.FirstOrDefault(l => RunnerHistory.Read(l) is { RanWell: true });
        foreach (var old in logs.Skip(keep).Where(l => l != good))
        {
            try
            {
                File.Delete(old.Path);
            }
            catch (IOException)
            {
                // Still open by a running process; try next time.
            }
        }
    }

    public void DeleteAll(Guid gameId)
    {
        var directory = DirectoryFor(gameId);
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    internal static string Mask(string name, string value) =>
        SecretName().IsMatch(name) && value.Length > 0 ? "********" : value;

    [GeneratedRegex("(?i)(token|secret|password|passwd|api_?key|auth)")]
    private static partial Regex SecretName();
}
