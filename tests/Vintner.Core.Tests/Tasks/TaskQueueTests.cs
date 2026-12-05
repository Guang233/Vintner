using Microsoft.Extensions.Logging.Abstractions;
using Vintner.Core.Localization;
using Vintner.Core.Tasks;

namespace Vintner.Core.Tests.Tasks;

public sealed class TaskQueueTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly TaskQueue _queue = new(new TaskQueueOptions { MaxConcurrency = 4 }, TimeProvider.System, NullLogger<TaskQueue>.Instance);

    public void Dispose() => _queue.Dispose();

    [Fact]
    public async Task Successful_task_reports_progress_log_and_completes()
    {
        var task = _queue.Enqueue(Request("t", async ctx =>
        {
            ctx.ReportProgress(0.5, LocalizableText.Of("half"));
            ctx.Log("hello");
            await Task.Yield();
        }));

        var state = await task.Completion.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(BackgroundTaskState.Succeeded, state);
        Assert.Equal(1, task.Progress);
        Assert.Equal("half", task.Status?.Key);
        Assert.Equal(["hello"], task.GetLogSnapshot());
        Assert.NotNull(task.StartedAt);
        Assert.NotNull(task.FinishedAt);
    }

    [Fact]
    public async Task Failing_task_captures_error_and_logs_it()
    {
        var task = _queue.Enqueue(Request("t", _ => throw new InvalidOperationException("boom")));

        var state = await task.Completion.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(BackgroundTaskState.Failed, state);
        Assert.IsType<InvalidOperationException>(task.Error);
        Assert.Contains(task.GetLogSnapshot(), l => l.Contains("boom", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Cancel_running_task_results_in_canceled()
    {
        var started = new TaskCompletionSource();
        var task = _queue.Enqueue(Request("t", async ctx =>
        {
            started.SetResult();
            await Task.Delay(Timeout, ctx.CancellationToken);
        }));

        await started.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        task.Cancel();
        var state = await task.Completion.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(BackgroundTaskState.Canceled, state);
    }

    [Fact]
    public async Task Cancel_queued_task_while_waiting_for_lock()
    {
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        var first = _queue.Enqueue(Request("first", async _ =>
        {
            started.SetResult();
            await release.Task;
        }, "res"));
        await started.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        var second = _queue.Enqueue(Request("second", _ => Task.CompletedTask, "res"));

        second.Cancel();
        var secondState = await second.Completion.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        release.SetResult();
        var firstState = await first.Completion.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(BackgroundTaskState.Canceled, secondState);
        Assert.Equal(BackgroundTaskState.Succeeded, firstState);
        Assert.Null(second.StartedAt);
    }

    [Fact]
    public async Task Tasks_sharing_a_lock_never_overlap()
    {
        var running = 0;
        var maxObserved = 0;

        async Task Work(ITaskContext ctx)
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref maxObserved, now);
            await Task.Delay(20, ctx.CancellationToken);
            Interlocked.Decrement(ref running);
        }

        var tasks = Enumerable.Range(0, 8).Select(i => _queue.Enqueue(Request($"t{i}", Work, "prefix:1"))).ToList();
        await Task.WhenAll(tasks.Select(t => t.Completion)).WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.All(tasks, t => Assert.Equal(BackgroundTaskState.Succeeded, t.State));
        Assert.Equal(1, maxObserved);
    }

    [Fact]
    public async Task Concurrency_is_limited_by_options()
    {
        using var queue = new TaskQueue(new TaskQueueOptions { MaxConcurrency = 2 }, TimeProvider.System, NullLogger<TaskQueue>.Instance);
        var running = 0;
        var maxObserved = 0;

        async Task Work(ITaskContext ctx)
        {
            InterlockedMax(ref maxObserved, Interlocked.Increment(ref running));
            await Task.Delay(30, ctx.CancellationToken);
            Interlocked.Decrement(ref running);
        }

        var tasks = Enumerable.Range(0, 6).Select(i => queue.Enqueue(Request($"t{i}", Work))).ToList();
        await Task.WhenAll(tasks.Select(t => t.Completion)).WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.InRange(maxObserved, 1, 2);
    }

    [Fact]
    public async Task Overlapping_lock_sets_do_not_deadlock()
    {
        var gate = new TaskCompletionSource();
        var a = _queue.Enqueue(Request("a", _ => gate.Task, "x", "y"));
        var b = _queue.Enqueue(Request("b", _ => Task.CompletedTask, "y", "x"));
        var c = _queue.Enqueue(Request("c", _ => Task.CompletedTask, "x"));

        gate.SetResult();
        await Task.WhenAll(a.Completion, b.Completion, c.Completion).WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.All(new[] { a, b, c }, t => Assert.Equal(BackgroundTaskState.Succeeded, t.State));
    }

    [Fact]
    public async Task ClearFinished_removes_only_finished_tasks_and_raises_events()
    {
        var gate = new TaskCompletionSource();
        var done = _queue.Enqueue(Request("done", _ => Task.CompletedTask));
        var pending = _queue.Enqueue(Request("pending", _ => gate.Task));
        await done.Completion.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        var removed = new List<BackgroundTask>();
        _queue.TaskRemoved += (_, t) => removed.Add(t);

        _queue.ClearFinished();

        Assert.Equal([done], removed);
        Assert.Equal([pending], _queue.Tasks);
        gate.SetResult();
        await pending.Completion.WaitAsync(Timeout, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Log_is_capped()
    {
        var task = _queue.Enqueue(Request("t", ctx =>
        {
            for (var i = 0; i < BackgroundTask.MaxLogLines + 10; i++)
            {
                ctx.Log(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            return Task.CompletedTask;
        }));
        await task.Completion.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        var log = task.GetLogSnapshot();
        Assert.Equal(BackgroundTask.MaxLogLines, log.Count);
        Assert.Equal("10", log[0]);
    }

    private static BackgroundTaskRequest Request(string key, Func<ITaskContext, Task> work, params string[] locks) => new()
    {
        Title = LocalizableText.Of(key),
        Work = work,
        Locks = locks,
    };

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)))
        {
            Interlocked.CompareExchange(ref target, value, current);
        }
    }
}
