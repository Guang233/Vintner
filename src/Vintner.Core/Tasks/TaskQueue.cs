using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Vintner.Core.Localization;

namespace Vintner.Core.Tasks;

public sealed class TaskQueueOptions
{
    /// <summary>Maximum number of tasks running at the same time.</summary>
    public int MaxConcurrency { get; set; } = 4;
}

public sealed partial class TaskQueue : ITaskQueue, IDisposable
{
    private readonly Lock _gate = new();
    private readonly List<BackgroundTask> _tasks = [];
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _slots;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TaskQueue> _logger;

    public TaskQueue(TaskQueueOptions options, TimeProvider timeProvider, ILogger<TaskQueue> logger)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxConcurrency, 1);
        _slots = new SemaphoreSlim(options.MaxConcurrency, options.MaxConcurrency);
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public IReadOnlyList<BackgroundTask> Tasks
    {
        get
        {
            lock (_gate)
            {
                return _tasks.ToArray();
            }
        }
    }

    public event EventHandler<BackgroundTask>? TaskAdded;

    public event EventHandler<BackgroundTask>? TaskRemoved;

    public BackgroundTask Enqueue(BackgroundTaskRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var task = new BackgroundTask(request, _timeProvider);
        lock (_gate)
        {
            _tasks.Add(task);
        }

        TaskAdded?.Invoke(this, task);
        _ = Task.Run(() => RunAsync(task));
        return task;
    }

    public void ClearFinished()
    {
        List<BackgroundTask> removed;
        lock (_gate)
        {
            removed = _tasks.Where(t => t.IsFinished).ToList();
            _tasks.RemoveAll(t => t.IsFinished);
        }

        foreach (var task in removed)
        {
            TaskRemoved?.Invoke(this, task);
        }
    }

    public void Dispose()
    {
        _slots.Dispose();
        foreach (var semaphore in _locks.Values)
        {
            semaphore.Dispose();
        }
    }

    private async Task RunAsync(BackgroundTask task)
    {
        var token = task.CancellationToken;
        var acquired = new List<SemaphoreSlim>();
        var hasSlot = false;
        try
        {
            // Locks are acquired in a stable order before the global slot so that
            // tasks waiting for a resource do not occupy a concurrency slot and
            // cannot deadlock each other.
            foreach (var key in task.Request.Locks.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                var semaphore = _locks.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));
                await semaphore.WaitAsync(token).ConfigureAwait(false);
                acquired.Add(semaphore);
            }

            await _slots.WaitAsync(token).ConfigureAwait(false);
            hasSlot = true;

            task.MarkRunning(_timeProvider.GetUtcNow());
            var title = task.Title.ToLogString();
            LogStarted(title);

            await task.Request.Work(new Context(task, this, title)).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();

            task.MarkFinished(BackgroundTaskState.Succeeded, _timeProvider.GetUtcNow());
            var elapsed = Elapsed(task);
            LogFinished(title, BackgroundTaskState.Succeeded, elapsed);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            task.MarkFinished(BackgroundTaskState.Canceled, _timeProvider.GetUtcNow());
            var elapsed = Elapsed(task);
            var canceled = task.Title.ToLogString();
            LogFinished(canceled, BackgroundTaskState.Canceled, elapsed);
        }
        catch (Exception ex)
        {
            task.AppendLog(ex.ToString());
            task.MarkFinished(BackgroundTaskState.Failed, _timeProvider.GetUtcNow(), ex);
            var elapsed = Elapsed(task);
            var failed = task.Title.ToLogString();
            LogFailed(ex, failed, elapsed);
        }
        finally
        {
            if (hasSlot)
            {
                _slots.Release();
            }

            foreach (var semaphore in acquired)
            {
                semaphore.Release();
            }
        }
    }

    private static string Elapsed(BackgroundTask task) =>
        task.StartedAt is { } start && task.FinishedAt is { } end
            ? (end - start).TotalSeconds.ToString("0.0 's'", System.Globalization.CultureInfo.InvariantCulture)
            : "-";

    [LoggerMessage(Level = LogLevel.Debug, Message = "Task started: {Title}")]
    private partial void LogStarted(string title);

    [LoggerMessage(Level = LogLevel.Information, Message = "Task {State}: {Title} ({Elapsed})")]
    private partial void LogFinished(string title, BackgroundTaskState state, string elapsed);

    [LoggerMessage(Level = LogLevel.Error, Message = "Task failed: {Title} ({Elapsed})")]
    private partial void LogFailed(Exception exception, string title, string elapsed);

    /// <summary>Task output also goes to the application log at Debug: written with the error if the task fails.</summary>
    [LoggerMessage(Level = LogLevel.Debug, Message = "[{Title}] {Line}")]
    private partial void LogTaskLine(string title, string line);

    private sealed class Context(BackgroundTask task, TaskQueue queue, string title) : ITaskContext
    {
        public CancellationToken CancellationToken => task.CancellationToken;

        public void ReportProgress(double? fraction, LocalizableText? status = null) => task.SetProgress(fraction, status);

        public void Log(string line)
        {
            task.AppendLog(line);
            queue.LogTaskLine(title, line);
        }
    }
}
