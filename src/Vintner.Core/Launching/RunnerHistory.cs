using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Vintner.Core.Runners;

namespace Vintner.Core.Launching;

/// <summary>A launch through Proton or Wine as its log tells it.</summary>
/// <param name="Build">What a self-updating "Proton-GE Latest" held then; the name for all others.</param>
public sealed record RunnerSession(string RunnerId, string RunnerName, string Build, DateTimeOffset StartedAt, TimeSpan Played, bool RanWell)
{
    public bool IsSameRunner(RunnerSession other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return RunnerId == other.RunnerId && Build == other.Build;
    }

    public bool IsRunner(Runner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        return RunnerId == runner.Id && Build == BuildOf(runner);
    }

    /// <summary>The runner of this session, or the same build installed under another name; null when it is gone.</summary>
    public Runner? FindInstalled(IReadOnlyList<Runner> runners) =>
        runners.FirstOrDefault(IsRunner)
        ?? runners.FirstOrDefault(r => RunnerId.StartsWith(r.Type.ToString(), StringComparison.OrdinalIgnoreCase) && BuildOf(r) == Build);

    private static string BuildOf(Runner runner) => runner.Version.Length > 0 ? runner.Version : runner.DisplayName;
}

/// <summary>
/// Which runner a game last ran well with, read from its launch logs
/// (docs/modules/05-launch-and-tracking.md §7).
/// </summary>
public static partial class RunnerHistory
{
    /// <summary>A game that got this far has started: failures end sooner, a short look at a working game does not.</summary>
    private static readonly TimeSpan Started = TimeSpan.FromSeconds(45);

    /// <summary>A crash or a stop from Vintner (a black screen, perhaps) says less: it takes a longer session.</summary>
    private static readonly TimeSpan StartedDespiteDoubts = TimeSpan.FromMinutes(10);

    /// <summary>The newest session that ran well; null when there is none in the logs.</summary>
    public static RunnerSession? LastGood(IEnumerable<LaunchLogInfo> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        return newestFirst.Select(Read).FirstOrDefault(s => s is { RanWell: true });
    }

    /// <summary>Null when the log is not of a finished launch through a runner, or cannot be read.</summary>
    public static RunnerSession? Read(LaunchLogInfo log)
    {
        ArgumentNullException.ThrowIfNull(log);
        try
        {
            var (head, tail) = ReadEnds(log.Path);
            return Parse(head, tail, log.CreatedAt);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static RunnerSession? Parse(string head, string tail, DateTimeOffset startedAt)
    {
        // What the game prints is not ours.
        var output = head.IndexOf("=== Output ===", StringComparison.Ordinal);
        var runner = RunnerLine().Match(output < 0 ? head : head[..output]);
        var ended = EndedLine().Match(tail);
        if (!runner.Success || !ended.Success)
        {
            return null;
        }

        var played = TimeSpan.TryParse(ended.Groups["played"].Value, CultureInfo.InvariantCulture, out var time) ? time : TimeSpan.Zero;
        var doubtful = ended.Groups["signal"].Success || Crash().IsMatch(tail[ended.Index..])
                                                      || tail.Contains(LaunchLogAnalyzer.StopRequested, StringComparison.Ordinal);
        var name = runner.Groups["name"].Value;
        return new RunnerSession(
            runner.Groups["id"].Value,
            name,
            runner.Groups["build"] is { Success: true } build ? build.Value : name,
            startedAt,
            played,
            ended.Groups["reason"].Value == "Exited" && played >= (doubtful ? StartedDespiteDoubts : Started));
    }

    /// <summary>The header and the summary; a debug log has gigabytes between them.</summary>
    private static (string Head, string Tail) ReadEnds(string path)
    {
        const int head = 64 << 10;
        const int tail = 256 << 10;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var start = new byte[Math.Min(head, stream.Length)];
        stream.ReadExactly(start);
        stream.Seek(-Math.Min(tail, stream.Length), SeekOrigin.End);
        var end = new byte[stream.Length - stream.Position];
        stream.ReadExactly(end);
        return (Encoding.UTF8.GetString(start), Encoding.UTF8.GetString(end));
    }

    // Names and ids can have brackets of their own: "Proton 9.0 (Beta) (proton:steam:Proton 9.0 (Beta)) at …".
    [GeneratedRegex(@"^Runner:[ ]+(?<name>.+?)(?: \[(?<build>[^\]\n]+)\])? \((?<id>(?:proton|wine):.+?)\)(?: at .*)?\r?$", RegexOptions.Multiline)]
    private static partial Regex RunnerLine();

    [GeneratedRegex(@"^=== Ended: reason=(?<reason>\w+), exit code=(?:-?\d+|unknown)(?<signal> \(killed by [^)]*\))?.*, played=(?<played>[\d.:]+)", RegexOptions.Multiline)]
    private static partial Regex EndedLine();

    // The diagnosis Vintner wrote (LaunchFinding.Summary).
    [GeneratedRegex(@"^- (?:crash in Wine|Python error|\.NET exception|killed by signal)\b", RegexOptions.Multiline)]
    private static partial Regex Crash();
}
