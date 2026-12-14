using System.Globalization;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Display;
using Vintner.Core.Diagnostics;

namespace Vintner.Logging;

/// <summary>
/// The application log (docs/02-architecture.md §6.2). Every event at Debug or above is kept in a
/// memory ring (like logcat's buffers); the daily file only gets what the <see cref="Filter"/>
/// lets through. When an error is logged, the filtered-out entries that preceded it are written
/// first, so the file shows how the error came about without being noisy the rest of the time.
/// </summary>
public sealed class LogHub : ILogEventSink, IDisposable
{
    public const int RecentCapacity = 1000;

    /// <summary>Filtered-out entries kept for the next error.</summary>
    public const int ContextCapacity = 200;

    private static readonly MessageTemplateTextFormatter MessageFormatter = new("{Message:lj}", CultureInfo.InvariantCulture);

    private readonly Lock _lock = new();
    private readonly Queue<LogLine> _recent = new();
    private readonly Queue<LogLine> _context = new();
    private readonly DailyLogWriter _writer;

    public LogHub(string directory, int retainedFiles = 14)
    {
        _writer = new DailyLogWriter(directory, "vintner-", retainedFiles);
    }

    /// <summary>Raised (on the logging thread) for every entry written to the file.</summary>
    public event Action<LogLine>? Written;

    public LogFilter Filter { get; set; } = LogFilter.Standard;

    /// <summary>The file entries are written to today.</summary>
    public string CurrentFile => _writer.PathFor(DateTime.Now);

    /// <summary>The newest entries at Debug and above, including ones not written to the file; oldest first.</summary>
    public IReadOnlyList<LogLine> Recent()
    {
        lock (_lock)
        {
            return [.. _recent];
        }
    }

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        var tag = logEvent.Properties.TryGetValue("SourceContext", out var source) && source is ScalarValue { Value: string category }
            ? LogTags.For(category)
            : LogTags.App;
        using var message = new StringWriter(CultureInfo.InvariantCulture);
        MessageFormatter.Format(logEvent, message);
        var detail = logEvent.Exception is { } exception ? SecretRedactor.Redact(exception.ToString()) : null;
        Add(LogLine.Create(logEvent.Timestamp, Priority(logEvent.Level), tag, SecretRedactor.Redact(message.ToString()), detail));
    }

    /// <summary>Adds an entry; written to the file if the filter allows it.</summary>
    public void Add(LogLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        List<LogLine> written = [];
        lock (_lock)
        {
            _recent.Enqueue(line);
            while (_recent.Count > RecentCapacity)
            {
                _recent.Dequeue();
            }

            if (!Filter.Allows(line.Tag, line.Priority))
            {
                _context.Enqueue(line);
                while (_context.Count > ContextCapacity)
                {
                    _context.Dequeue();
                }

                return;
            }

            if (line.Priority >= LogPriority.Error && _context.Count > 0)
            {
                written.Add(line with
                {
                    Priority = LogPriority.Info,
                    Tag = "Log",
                    Message = $"↓ {_context.Count} earlier entries below the log level, kept in memory and written because of the error that follows",
                    Detail = null,
                });
                written.AddRange(_context);
                written.Add(line with { Priority = LogPriority.Info, Tag = "Log", Message = "↑ end of earlier entries", Detail = null });
                _context.Clear();
            }

            written.Add(line);
            foreach (var entry in written)
            {
                _writer.Write(DateTime.Now, entry.Format());
            }
        }

        foreach (var entry in written)
        {
            Written?.Invoke(entry);
        }
    }

    public void Dispose() => _writer.Dispose();

    public static LogPriority Priority(LogEventLevel level) => level switch
    {
        LogEventLevel.Verbose => LogPriority.Verbose,
        LogEventLevel.Debug => LogPriority.Debug,
        LogEventLevel.Information => LogPriority.Info,
        LogEventLevel.Warning => LogPriority.Warn,
        LogEventLevel.Error => LogPriority.Error,
        _ => LogPriority.Fatal,
    };

    public static LogEventLevel Level(LogPriority priority) => priority switch
    {
        LogPriority.Verbose => LogEventLevel.Verbose,
        LogPriority.Debug => LogEventLevel.Debug,
        LogPriority.Info => LogEventLevel.Information,
        LogPriority.Warn => LogEventLevel.Warning,
        LogPriority.Error => LogEventLevel.Error,
        _ => LogEventLevel.Fatal,
    };
}

/// <summary><c>&lt;prefix&gt;yyyyMMdd.log</c> per local day, keeping the newest <c>retained</c> files.</summary>
internal sealed class DailyLogWriter(string directory, string prefix, int retained) : IDisposable
{
    private StreamWriter? _writer;
    private DateOnly _day;

    public string PathFor(DateTime local) =>
        Path.Combine(directory, $"{prefix}{local.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log");

    public void Write(DateTime now, string text)
    {
        try
        {
            var day = DateOnly.FromDateTime(now);
            if (_writer is null || day != _day)
            {
                _writer?.Dispose();
                Directory.CreateDirectory(directory);
                var stream = new FileStream(PathFor(now), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                _writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                _day = day;
                DeleteOld();
            }

            _writer.WriteLine(text);
        }
        catch (IOException)
        {
            // Logging must never take the application down.
            _writer?.Dispose();
            _writer = null;
        }
        catch (UnauthorizedAccessException)
        {
            _writer = null;
        }
    }

    public void Dispose()
    {
        _writer?.Dispose();
        _writer = null;
    }

    private void DeleteOld()
    {
        foreach (var old in new DirectoryInfo(directory).EnumerateFiles(prefix + "*.log")
                     .OrderByDescending(f => f.Name, StringComparer.Ordinal)
                     .Skip(retained))
        {
            try
            {
                old.Delete();
            }
            catch (IOException)
            {
                // Retried on the next day change.
            }
        }
    }
}
