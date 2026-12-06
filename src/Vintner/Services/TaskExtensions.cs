using Avalonia.Threading;
using Serilog;

namespace Vintner.Services;

public static class TaskExtensions
{
    /// <summary>Shows failures to the user; set by <see cref="UiShell"/>.</summary>
    internal static Action<Exception>? Report { get; set; }

    /// <summary>
    /// Runs a task without awaiting it; failures are logged and shown instead of disappearing
    /// (or surfacing much later as unobserved exceptions).
    /// </summary>
    public static void Forget(this Task task)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (task.IsCompletedSuccessfully)
        {
            return;
        }

        task.ContinueWith(
            static t =>
            {
                var exception = t.Exception!.GetBaseException();
                Log.Error(exception, "Background operation failed");
                if (Report is { } report)
                {
                    Dispatcher.UIThread.Post(() => report(exception));
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
