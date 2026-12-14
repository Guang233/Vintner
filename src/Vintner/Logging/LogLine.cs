using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Vintner.Core.Diagnostics;

namespace Vintner.Logging;

/// <summary>
/// One application log entry in logcat's "threadtime"-like layout:
/// <c>12-14 15:33:01.105 I Steam    : message</c>, followed by exception lines (stack trace) if any.
/// </summary>
/// <param name="Time">Local time as written, <c>MM-dd HH:mm:ss.fff</c>; empty for free text (crash report headers).</param>
/// <param name="Detail">Continuation lines: the exception with its stack trace.</param>
public sealed partial record LogLine(string Time, LogPriority Priority, string Tag, string Message, string? Detail = null)
{
    public const string TimeFormat = "MM-dd HH:mm:ss.fff";
    private const int TagWidth = 9;

    public char Letter => LogFilter.Letter(Priority);

    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    // For styling in the log viewer.
    public bool IsMuted => Priority <= LogPriority.Debug;

    public bool IsWarning => Priority == LogPriority.Warn;

    public bool IsError => Priority >= LogPriority.Error;

    public bool HasHeader => Time.Length > 0;

    public static LogLine Create(DateTimeOffset time, LogPriority priority, string tag, string message, string? detail = null) =>
        new(time.LocalDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture), priority, tag, message, detail);

    /// <summary>The entry as written to the file.</summary>
    public string Format()
    {
        var header = Time.Length == 0 ? Message : $"{Time} {Letter} {Tag.PadRight(TagWidth)}: {Message}";
        return HasDetail ? header + "\n" + Detail : header;
    }

    /// <summary>
    /// Splits a log file into entries. Reads this format and the earlier Serilog one
    /// (<c>2026-12-14 15:33:01.105 +08:00 [INF] Vintner.Core.Steam.SteamService: …</c>);
    /// text before the first entry (a crash report header) becomes one free-text entry.
    /// </summary>
    public static IEnumerable<LogLine> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        LogLine? current = null;
        var detail = new StringBuilder();
        var preamble = new StringBuilder();

        LogLine Complete(LogLine line) => detail.Length == 0 ? line : line with { Detail = detail.ToString().TrimEnd('\n') };

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var next = TryParseHeader(line);
            if (next is not null)
            {
                if (current is not null)
                {
                    yield return Complete(current);
                }
                else if (preamble.ToString().Trim().Length > 0)
                {
                    yield return new LogLine(string.Empty, LogPriority.Info, LogTags.App, preamble.ToString().Trim('\n'));
                }

                current = next;
                detail.Clear();
            }
            else if (current is null)
            {
                preamble.Append(line).Append('\n');
            }
            else
            {
                detail.Append(line).Append('\n');
            }
        }

        if (current is not null)
        {
            yield return Complete(current);
        }
        else if (preamble.ToString().Trim().Length > 0)
        {
            yield return new LogLine(string.Empty, LogPriority.Info, LogTags.App, preamble.ToString().Trim('\n'));
        }
    }

    private static LogLine? TryParseHeader(string line)
    {
        var match = Entry().Match(line);
        if (match.Success && LogFilter.TryParseLetter(match.Groups[2].Value[0], out var priority))
        {
            return new LogLine(match.Groups[1].Value, priority, match.Groups[3].Value, match.Groups[4].Value);
        }

        match = SerilogEntry().Match(line);
        if (!match.Success)
        {
            return null;
        }

        var level = match.Groups[2].Value switch
        {
            "VRB" => LogPriority.Verbose,
            "DBG" => LogPriority.Debug,
            "WRN" => LogPriority.Warn,
            "ERR" => LogPriority.Error,
            "FTL" => LogPriority.Fatal,
            _ => LogPriority.Info,
        };
        var time = DateTime.TryParseExact(match.Groups[1].Value, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t.ToString(TimeFormat, CultureInfo.InvariantCulture)
            : match.Groups[1].Value;
        return new LogLine(time, level, LogTags.For(match.Groups[3].Value), match.Groups[4].Value);
    }

    [GeneratedRegex(@"^(\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}) ([VDIWEF]) (\S+?) *: (.*)$")]
    private static partial Regex Entry();

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}) [+-]\d{2}:\d{2} \[([A-Z]{3})\] ([^:]*): ?(.*)$")]
    private static partial Regex SerilogEntry();
}
