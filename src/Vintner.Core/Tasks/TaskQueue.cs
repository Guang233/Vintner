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
            LogStarted(task.Id, task.Title.Key);

            await task.Request.Work(new Context(task)).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();

            task.MarkFinished(BackgroundTaskState.Succeeded, _timeProvider.GetUtcNow());
            LogFinished(task.Id, task.Title.Key, BackgroundTaskState.Succeeded);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            task.MarkFinished(BackgroundTaskState.Canceled, _timeProvider.GetUtcNow());
            LogFinished(task.Id, task.Title.Key, BackgroundTaskState.Canceled);
        }
        catch (Exception ex)
        {
            task.AppendLog(ex.ToString());
            task.MarkFinished(BackgroundTaskState.Failed, _timeProvider.GetUtcNow(), ex);
            LogFailed(ex, task.Id, task.Title.Key);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Task {TaskId} ({Title}) started")]
    private partial void LogStarted(Guid taskId, string title);

    [LoggerMessage(Level = LogLevel.Information, Message = "Task {TaskId} ({Title}) finished: {State}")]
    private partial void LogFinished(Guid taskId, string title, BackgroundTaskState state);

    [LoggerMessage(Level = LogLevel.Error, Message = "Task {TaskId} ({Title}) failed")]
    private partial void LogFailed(Exception exception, Guid taskId, string title);

    private sealed class Context(BackgroundTask task) : ITaskContext
    {
        public CancellationToken CancellationToken => task.CancellationToken;

        public void ReportProgress(double? fraction, LocalizableText? status = null) => task.SetProgress(fraction, status);

        public void Log(string line) => task.AppendLog(line);
    }
}
