using System.Collections.ObjectModel;
using Avalonia.Controls.Notifications;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using SukiUI.Toasts;
using Vintner.Core.Localization;
using Vintner.Core.Tasks;
using Vintner.Localization;

namespace Vintner.ViewModels.Tasks;

/// <summary>Global task panel opened from the title bar (docs/06-ui-design.md §4.11).</summary>
public sealed partial class TaskPanelViewModel : ViewModelBase
{
    private readonly ITaskQueue _queue;
    private readonly ISukiToastManager _toasts;

    public TaskPanelViewModel(ITaskQueue queue, ISukiToastManager toasts)
    {
        _queue = queue;
        _toasts = toasts;
        _queue.TaskAdded += (_, task) => Dispatcher.UIThread.Post(() => Add(task));
        _queue.TaskRemoved += (_, task) => Dispatcher.UIThread.Post(() => Remove(task));
        foreach (var task in _queue.Tasks)
        {
            Add(task);
        }
    }

    /// <summary>Newest first.</summary>
    public ObservableCollection<TaskItemViewModel> Items { get; } = [];

    public int ActiveCount => Items.Count(i => !i.IsFinished);

    public bool HasActive => ActiveCount > 0;

    public bool IsEmpty => Items.Count == 0;

    public bool HasFinished => Items.Any(i => i.IsFinished);

    [RelayCommand]
    private void ClearFinished() => _queue.ClearFinished();

    private void Add(BackgroundTask task)
    {
        if (Items.Any(i => i.Task == task))
        {
            return;
        }

        var item = new TaskItemViewModel(task);
        item.Finished += OnItemFinished;
        item.PropertyChanged += (_, _) => NotifyCounts();
        Items.Insert(0, item);
        NotifyCounts();
    }

    private void Remove(BackgroundTask task)
    {
        var item = Items.FirstOrDefault(i => i.Task == task);
        if (item is null)
        {
            return;
        }

        item.Detach();
        Items.Remove(item);
        NotifyCounts();
    }

    private void OnItemFinished(object? sender, EventArgs e)
    {
        var item = (TaskItemViewModel)sender!;
        NotifyCounts();

        var title = Localizer.Instance.Format(item.Task.Title);
        switch (item.Task.State)
        {
            case BackgroundTaskState.Succeeded:
                _toasts.CreateToast()
                    .WithTitle(Localizer.Instance.Format(LocalizableText.Of("Tasks.Toast.Succeeded", ("title", title))))
                    .OfType(NotificationType.Success)
                    .Dismiss().After(TimeSpan.FromSeconds(4))
                    .Dismiss().ByClicking()
                    .Queue();
                break;
            case BackgroundTaskState.Failed:
                _toasts.CreateToast()
                    .WithTitle(Localizer.Instance.Format(LocalizableText.Of("Tasks.Toast.Failed", ("title", title))))
                    .WithContent(item.ErrorMessage ?? string.Empty)
                    .OfType(NotificationType.Error)
                    .Dismiss().After(TimeSpan.FromSeconds(8))
                    .Dismiss().ByClicking()
                    .Queue();
                break;
        }
    }

    private void NotifyCounts()
    {
        OnPropertyChanged(nameof(ActiveCount));
        OnPropertyChanged(nameof(HasActive));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasFinished));
    }
}
