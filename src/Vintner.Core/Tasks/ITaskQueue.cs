namespace Vintner.Core.Tasks;

/// <summary>
/// Runs long operations (downloads, prefix creation, winetricks, installers) in the
/// background with progress, cancellation, logs and resource locks
/// (docs/02-architecture.md §6.1).
/// </summary>
public interface ITaskQueue
{
    /// <summary>Snapshot of tasks that have not been cleared, oldest first.</summary>
    IReadOnlyList<BackgroundTask> Tasks { get; }

    event EventHandler<BackgroundTask>? TaskAdded;

    event EventHandler<BackgroundTask>? TaskRemoved;

    BackgroundTask Enqueue(BackgroundTaskRequest request);

    /// <summary>Removes finished tasks from <see cref="Tasks"/>.</summary>
    void ClearFinished();
}
