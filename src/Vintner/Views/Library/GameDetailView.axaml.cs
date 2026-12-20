using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Threading;
using Vintner.Animation;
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
            _viewModel.Item.PropertyChanged -= OnItemChanged;
        }

        _viewModel = DataContext as GameDetailViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelChanged;
            _viewModel.Item.PropertyChanged += OnItemChanged;
            _favorite = _viewModel.Item.IsFavorite;
            PlayHero();
        }
    }

    /// <summary>
    /// The hero's height for a page <paramref name="width"/> wide (the hero's own width) in a
    /// <paramref name="viewport"/> this tall: hero artwork is about 3.1:1 (Steam's library hero),
    /// so it shows whole where it can, but it leaves the window at least 55 % for the tabs below,
    /// and it never gets so flat that the title and the buttons crowd it.
    /// </summary>
    internal static double HeroHeight(double width, double viewport) =>
        Math.Max(MinHeroHeight, Math.Min(width / 3.1, Math.Min(viewport * 0.45, MaxHeroHeight)));

    private const double MinHeroHeight = 220, MaxHeroHeight = 480;

    // The page's side margins (32 and 20) are what the hero is narrower than the page.
    private void OnPageSizeChanged(object? sender, SizeChangedEventArgs e) =>
        Hero.Height = HeroHeight(e.NewSize.Width - 52, e.NewSize.Height);

    // The artwork settles slowly from slightly enlarged; the title rises a beat later.
    private void PlayHero()
    {
        Choreo.Enter(HeroArt, Moves.HeroSettle);
        Choreo.Enter(HeroTitle, Moves.HeroTitle, Moves.HeroTitleDelay);
    }

    // Favoriting pops the heart; un-favoriting just swaps the glyph.
    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(GameItemViewModel.IsFavorite) or "" or null))
        {
            return;
        }

        if (_viewModel?.Item.IsFavorite == true && !_favorite)
        {
            Choreo.Enter(FavoriteIcon, Moves.HeartPop);
        }

        _favorite = _viewModel?.Item.IsFavorite == true;
    }

    private bool _favorite;

    /// <summary>New artwork settles in; a running game's log is followed at its end, like <c>tail -f</c>.</summary>
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GameDetailViewModel.HeroImage) && _viewModel?.HeroImage is not null)
        {
            Choreo.Enter(HeroArt, Moves.HeroSettle);
        }

        if (e.PropertyName == nameof(GameDetailViewModel.LogContent) && _viewModel is { IsLogLive: true })
        {
            Dispatcher.UIThread.Post(() => LogScroller.ScrollToEnd(), DispatcherPriority.Background);
        }
    }
}
