using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Vintner.ViewModels.Dialogs;

namespace Vintner.Views.Dialogs;

/// <summary>Keeps the newest entry in view (like <c>logcat</c>) when the list is rebuilt or grows.</summary>
public partial class LogViewerDialogView : UserControl
{
    private LogViewerDialogViewModel? _viewModel;

    public LogViewerDialogView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
            _viewModel.Entries.CollectionChanged -= OnEntriesChanged;
        }

        _viewModel = DataContext as LogViewerDialogViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelChanged;
            _viewModel.Entries.CollectionChanged += OnEntriesChanged;
            ScrollToEnd();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _viewModel?.Detach();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LogViewerDialogViewModel.Entries) && _viewModel is not null)
        {
            _viewModel.Entries.CollectionChanged -= OnEntriesChanged;
            _viewModel.Entries.CollectionChanged += OnEntriesChanged;
            ScrollToEnd();
        }
    }

    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScrollToEnd();

    private void ScrollToEnd() => Dispatcher.UIThread.Post(() =>
    {
        if (_viewModel is { Entries.Count: > 0 } viewModel)
        {
            EntryList.ScrollIntoView(viewModel.Entries.Count - 1);
        }
    }, DispatcherPriority.Background);
}
