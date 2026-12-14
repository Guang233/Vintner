using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Threading;
using Vintner.ViewModels.Library;

namespace Vintner.Views.Library;

public partial class GameDetailView : UserControl
{
    private GameDetailViewModel? _viewModel;

    public GameDetailView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        _viewModel = DataContext as GameDetailViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelChanged;
        }
    }

    /// <summary>A running game's log is followed at its end, like <c>tail -f</c>.</summary>
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GameDetailViewModel.LogContent) && _viewModel is { IsLogLive: true })
        {
            Dispatcher.UIThread.Post(() => LogScroller.ScrollToEnd(), DispatcherPriority.Background);
        }
    }
}
