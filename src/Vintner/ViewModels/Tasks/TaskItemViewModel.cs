using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Tasks;
using Vintner.Localization;
using Vintner.Services;

namespace Vintner.ViewModels.Tasks;

public sealed partial class TaskItemViewModel : ViewModelBase
{
    private const int VisibleLogLines = 200;

    private readonly BackgroundTask _task;
    private bool _logRefreshPending;
    private bool _finishedRaised;

    public TaskItemViewModel(BackgroundTask task)
    {
        _task = task;
        _task.Changed += OnTaskChanged;
        _task.LogAppended += OnLogAppended;
        Localizer.Instance.CultureChanged += OnCultureChanged;
        Refresh();
    }

    /// <summary>Raised once on the UI thread when the task reaches a final state.</summary>
    public event EventHandler? Finished;

    public BackgroundTask Task => _task;

    public string Title => Localizer.Instance.Format(_task.Title);

    public string StateText => Localizer.Instance[$"Tasks.State.{_task.State}"];

    public string? StatusText => _task.Status is null ? null : Localizer.Instance.Format(_task.Status);

    public string? ErrorMessage => UiShell.Describe(_task.Error);

    public bool IsRunning => _task.State == BackgroundTaskState.Running;

    public bool IsFinished => _task.IsFinished;

    public bool IsFailed => _task.State == BackgroundTaskState.Failed;

    public bool IsSucceeded => _task.State == BackgroundTaskState.Succeeded;

    public bool CanCancel => _task.IsCancellable && !_task.IsFinished;

    public bool IsIndeterminate => _task.State == BackgroundTaskState.Running && _task.Progress is null;

    /// <summary>0..100 for the progress bar.</summary>
    public double ProgressPercent => (_task.Progress ?? 0) * 100;

    [ObservableProperty]
    public partial string LogText { get; set; } = string.Empty;

    public bool HasLog => LogText.Length > 0;

    [RelayCommand]
    private void Cancel() => _task.Cancel();

    /// <summary>Unsubscribes from the task and global events.</summary>
    public void Detach()
    {
        _task.Changed -= OnTaskChanged;
        _task.LogAppended -= OnLogAppended;
        Localizer.Instance.CultureChanged -= OnCultureChanged;
    }

    private void OnTaskChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Refresh);

    private void OnLogAppended(object? sender, string e)
    {
        // Coalesce bursts of output into one UI update.
        if (_logRefreshPending)
        {
            return;
        }

        _logRefreshPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _logRefreshPending = false;
            RefreshLog();
        }, DispatcherPriority.Background);
    }

    private void OnCultureChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
        RefreshLog();

        if (_task.IsFinished && !_finishedRaised)
        {
            _finishedRaised = true;
            Finished?.Invoke(this, EventArgs.Empty);
        }
    }

    private void RefreshLog()
    {
        var lines = _task.GetLogSnapshot();
        LogText = string.Join('\n', lines.Skip(Math.Max(0, lines.Count - VisibleLogLines)));
        OnPropertyChanged(nameof(HasLog));
    }
}
