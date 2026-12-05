using Vintner.Core.Localization;

namespace Vintner.Core.Tasks;

public enum BackgroundTaskState
{
    Queued,
    Running,
    Succeeded,
    Failed,
    Canceled,
}

/// <summary>Describes work to be executed by the <see cref="ITaskQueue"/>.</summary>
public sealed record BackgroundTaskRequest
{
    public required LocalizableText Title { get; init; }

    public required Func<ITaskContext, Task> Work { get; init; }

    /// <summary>
    /// Resource keys (e.g. <c>prefix:&lt;id&gt;</c>, <c>runner:&lt;name&gt;</c>). Tasks sharing a key
    /// never run concurrently.
    /// </summary>
    public IReadOnlyCollection<string> Locks { get; init; } = [];

    public bool IsCancellable { get; init; } = true;
}

/// <summary>Passed to running work to report progress and output.</summary>
public interface ITaskContext
{
    CancellationToken CancellationToken { get; }

    /// <param name="fraction">0..1, or null for indeterminate progress.</param>
    /// <param name="status">Optional status line, e.g. the current step.</param>
    void ReportProgress(double? fraction, LocalizableText? status = null);

    /// <summary>Appends a line to the task log (e.g. external tool output).</summary>
    void Log(string line);
}

/// <summary>
/// A task submitted to the queue. State is updated from worker threads;
/// subscribers must marshal to the UI thread themselves.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Reliability",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The CancellationTokenSource has no timer; disposing it would race with Cancel().")]
public sealed class BackgroundTask
{
    public const int MaxLogLines = 5000;

    private readonly Lock _gate = new();
    private readonly List<string> _log = [];
    private readonly CancellationTokenSource _cancellation = new();
    private readonly TaskCompletionSource<BackgroundTaskState> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal BackgroundTask(BackgroundTaskRequest request, TimeProvider timeProvider)
    {
        Request = request;
        CreatedAt = timeProvider.GetUtcNow();
    }

    public Guid Id { get; } = Guid.NewGuid();

    internal BackgroundTaskRequest Request { get; }

    public LocalizableText Title => Request.Title;

    public bool IsCancellable => Request.IsCancellable;

    public BackgroundTaskState State { get; private set; } = BackgroundTaskState.Queued;

    public bool IsFinished => State is BackgroundTaskState.Succeeded or BackgroundTaskState.Failed or BackgroundTaskState.Canceled;

    /// <summary>0..1, or null when indeterminate.</summary>
    public double? Progress { get; private set; }

    public LocalizableText? Status { get; private set; }

    public Exception? Error { get; private set; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? FinishedAt { get; private set; }

    /// <summary>Completes with the final state; never faults.</summary>
    public Task<BackgroundTaskState> Completion => _completion.Task;

    internal CancellationToken CancellationToken => _cancellation.Token;

    /// <summary>Raised when state, progress or status changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised for each appended log line.</summary>
    public event EventHandler<string>? LogAppended;

    public IReadOnlyList<string> GetLogSnapshot()
    {
        lock (_gate)
        {
            return _log.ToArray();
        }
    }

    /// <summary>Requests cancellation. Has no effect on finished or non-cancellable tasks.</summary>
    public void Cancel()
    {
        if (!IsCancellable || IsFinished)
        {
            return;
        }

        _cancellation.Cancel();
    }

    internal void MarkRunning(DateTimeOffset now)
    {
        StartedAt = now;
        State = BackgroundTaskState.Running;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void MarkFinished(BackgroundTaskState state, DateTimeOffset now, Exception? error = null)
    {
        Error = error;
        FinishedAt = now;
        State = state;
        if (state == BackgroundTaskState.Succeeded)
        {
            Progress = 1;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        _completion.TrySetResult(state);
    }

    internal void SetProgress(double? fraction, LocalizableText? status)
    {
        Progress = fraction is null ? null : Math.Clamp(fraction.Value, 0, 1);
        if (status is not null)
        {
            Status = status;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void AppendLog(string line)
    {
        lock (_gate)
        {
            if (_log.Count >= MaxLogLines)
            {
                _log.RemoveAt(0);
            }

            _log.Add(line);
        }

        LogAppended?.Invoke(this, line);
    }
}
