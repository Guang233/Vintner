using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Vintner.Animation;
using Vintner.Controls;
using Vintner.ViewModels.Library;

namespace Vintner.Views.Library;

public partial class LibraryPageView : UserControl
{
    /// <summary>Cards prepared before this moment are dealt in; later ones (scrolling) just appear.</summary>
    private DateTime _dealUntil;
    private LibraryPageViewModel? _library;

    public LibraryPageView()
    {
        InitializeComponent();
        SortButton.Click += (_, _) => ShowSortMenu();
        GridRepeater.ElementPrepared += (_, e) => Deal(e.Element, e.Index, Moves.CardDeal, Moves.CardStagger);
        ListRepeater.ElementPrepared += (_, e) => Deal(e.Element, e.Index, Moves.RowDeal, Moves.RowStagger);
        DataContextChanged += (_, _) => Attach(DataContext as LibraryPageViewModel);
        GridScroller.SizeChanged += (_, e) => FitCovers(e.NewSize.Width - GridScroller.Padding.Left - GridScroller.Padding.Right);
    }

    /// <summary>The width a cover card aims for, the least it may shrink to, and the gap between cards.</summary>
    internal const double CoverWidth = 180, MinCoverWidth = 150, CoverGap = 28;

    /// <summary>
    /// The width of the cover cards for a row <paramref name="available"/> wide: the column count
    /// that brings the cards closest to <see cref="CoverWidth"/>, each card then sized so the
    /// columns fill the row exactly, instead of leaving a strip less than a card wide on the
    /// right. Cards stay about the same size at every window shape; only the count changes.
    /// </summary>
    internal static double CoverWidthFor(double available)
    {
        var columns = Math.Max(1, Math.Round((available + CoverGap) / (CoverWidth + CoverGap)));
        double Width(double n) => Math.Floor((available - ((n - 1) * CoverGap)) / n);
        while (columns > 1 && Width(columns) < MinCoverWidth)
        {
            columns--;
        }

        return Math.Max(MinCoverWidth, Width(columns));
    }

    private void FitCovers(double available)
    {
        if (available <= 0)
        {
            return;
        }

        var width = CoverWidthFor(available);
        if (GridRepeater.Resources["VtCoverWidth"] is double current && current == width)
        {
            return;
        }

        if (GridRepeater.Layout is Avalonia.Layout.UniformGridLayout layout)
        {
            layout.MinItemWidth = width;
        }

        GridRepeater.Resources["VtCoverWidth"] = width;
        GridRepeater.Resources["VtCoverHeight"] = Math.Round(width * 1.5);
    }

    private void Attach(LibraryPageViewModel? library)
    {
        if (_library is not null)
        {
            _library.Dealt -= OnDealt;
            _library.PropertyChanged -= OnLibraryChanged;
            _library.PropertyChanging -= OnLibraryChanging;
        }

        _library = library;
        if (library is not null)
        {
            library.Dealt += OnDealt;
            library.PropertyChanged += OnLibraryChanged;
            library.PropertyChanging += OnLibraryChanging;
        }

        Flight.Stop();
        LibraryRoot.IsVisible = library?.HasDetail != true;
        DetailHost.IsVisible = library?.HasDetail == true;
    }

    // The next round of prepared elements (the new filter's games) is dealt in.
    private void OnDealt(object? sender, EventArgs e)
    {
        _dealUntil = DateTime.UtcNow + TimeSpan.FromMilliseconds(450);
    }

    private void Deal(Control element, int index, Entrance move, TimeSpan step)
    {
        if (DateTime.UtcNow < _dealUntil)
        {
            Choreo.Enter(element, move, Choreo.Stagger(index, step, max: 14));
        }
        else
        {
            // A recycled element may still carry a dealt state; scrolling shows it as is.
            element.Transitions = null;
            element.Opacity = 1;
            element.RenderTransform = null;
        }
    }

    /// <summary>Where the page being closed leaves its cover, taken before its view is gone.</summary>
    private (GameItemViewModel Item, FlightLook Look, FlightPose Pose)? _leaving;

    private void OnLibraryChanging(object? sender, System.ComponentModel.PropertyChangingEventArgs e)
    {
        if (e.PropertyName != nameof(LibraryPageViewModel.Detail))
        {
            return;
        }

        _leaving = null;
        if (_library?.Detail is not { } detail || !CanFly || DetailView is not { } view)
        {
            return;
        }

        var (part, isHero) = view.FlightEnd;
        var pose = Flight.IsFlying ? Flight.Pose : PoseOf(part, isHero ? 1 : 0); // closed while still opening: turns round where it is
        if (pose is { } from)
        {
            _leaving = (detail.Item, LookOf(detail.Item, detail), from);
        }
    }

    // Opening a game brings its page forward, going back settles the library into place; the
    // game's cover, where the library shows it, travels between the two.
    private void OnLibraryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LibraryPageViewModel.HasDetail) || _library is null)
        {
            return;
        }

        var leaving = _leaving;
        _leaving = null;
        Flight.Stop();
        DetailHost.IsVisible = _library.HasDetail;
        if (_library.Detail is { } detail)
        {
            if (!IsLoaded || !LibraryRoot.IsVisible || !CanFly || !Open(detail))
            {
                LibraryRoot.IsVisible = false;
                if (IsLoaded)
                {
                    Choreo.Enter(DetailHost, Moves.DetailOpen);
                }
            }

            return;
        }

        LibraryRoot.IsVisible = true;
        if (IsLoaded && !(leaving is { } from && Return(from.Item, from.Look, from.Pose)))
        {
            Choreo.Enter(LibraryRoot, Moves.LibraryReturn);
        }
    }

    private bool CanFly => IsEffectivelyVisible && !Motion.Reduced && !Choreo.IsInstant(this);

    private GameDetailView? DetailView => DetailHost.GetVisualDescendants().OfType<GameDetailView>().FirstOrDefault();

    private bool Open(GameDetailViewModel detail)
    {
        if (CoverOf(detail.Item) is not { } cover || PoseOf(cover, 0) is not { } from)
        {
            return false;
        }

        DetailHost.UpdateLayout();
        if (DetailView is not { } view)
        {
            return false;
        }

        view.AwaitCover();
        Choreo.Settle(LibraryRoot);
        Choreo.Enter(DetailHost, Moves.AroundCover, Moves.AroundCoverDelay);
        cover.Opacity = 0;
        LibraryRoot.IsHitTestVisible = false;
        detail.PropertyChanged += OnDetailChanged;
        Flight.Fly(
            LookOf(detail.Item, detail), from,
            () => PoseOf(view.FlightEnd.Part, 1),
            Moves.CoverOpen, Moves.CoverHandover,
            elapsed =>
            {
                LibraryRoot.Opacity = Math.Max(0, 1 - (elapsed / Moves.LibraryLeave));
                LibraryRoot.IsVisible = LibraryRoot.Opacity > 0;
            },
            view.CoverLanded,
            () =>
            {
                detail.PropertyChanged -= OnDetailChanged;
                view.CoverLanded();
                cover.ClearValue(OpacityProperty);
                LibraryRoot.ClearValue(OpacityProperty);
                LibraryRoot.ClearValue(IsHitTestVisibleProperty);
                LibraryRoot.IsVisible = _library?.HasDetail != true;
            });
        return true;

        void OnDetailChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(GameDetailViewModel.HeroImage))
            {
                Flight.ShowHero(detail.HeroImage, detail.IsHeroBlurred);
            }
        }
    }

    private bool Return(GameItemViewModel item, FlightLook look, FlightPose from)
    {
        LibraryRoot.UpdateLayout(); // the window may have changed its size since the library was last shown
        if (CoverOf(item) is not { } cover)
        {
            return false;
        }

        Choreo.Enter(LibraryRoot, Moves.AroundCover);
        cover.Opacity = 0;
        Flight.Fly(
            look, from, () => PoseOf(cover, 0), Moves.CoverReturn, TimeSpan.Zero, _ => { },
            () => { },
            () => cover.ClearValue(OpacityProperty));
        return true;
    }

    /// <summary>The cover of <paramref name="item"/> in the grid or list, if enough of it is in view for a flight to make sense.</summary>
    private Border? CoverOf(GameItemViewModel item)
    {
        var index = _library?.Visible.IndexOf(item) ?? -1;
        var repeater = _library?.IsListView == true ? ListRepeater : GridRepeater;
        if (index < 0 || repeater.TryGetElement(index) is not { } element
            || element.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("Cover")) is not { } cover
            || repeater.FindAncestorOfType<ScrollViewer>() is not { } scroller
            || PoseOf(cover, 0) is not { } pose || PoseOf(scroller, 0) is not { } view)
        {
            return null;
        }

        return pose.Frame.Intersect(view.Frame).Height >= pose.Frame.Height * 0.4 ? cover : null;
    }

    private FlightPose? PoseOf(Control part, double hero) =>
        part.Bounds.Width > 0 && part.TransformToVisual(Flight) is { } matrix
            ? new FlightPose(new Rect(part.Bounds.Size).TransformToAABB(matrix), (part as Border)?.CornerRadius.TopLeft ?? 0, hero)
            : null;

    private static FlightLook LookOf(GameItemViewModel item, GameDetailViewModel detail) =>
        new(item.CoverBrush, item.CoverImage, item.IsCoverBlurred, item.Initials, item.HeroBrush, detail.HeroImage, detail.IsHeroBlurred);

    // The sort orders as a menu with the current one checked.
    private void ShowSortMenu()
    {
        if (DataContext is not LibraryPageViewModel library)
        {
            return;
        }

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var option in library.SortOptions)
        {
            var item = new MenuItem { Header = option.Label, ToggleType = MenuItemToggleType.Radio, IsChecked = option == library.SelectedSort };
            item.Click += (_, _) => library.SelectedSort = option;
            menu.Items.Add(item);
        }

        menu.ShowAt(SortButton);
    }

    /// <summary>Clicking a card or row opens the game's details, unless a button inside was clicked.</summary>
    private void OnItemTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) is not null)
        {
            return;
        }

        if ((sender as Control)?.DataContext is GameItemViewModel item)
        {
            item.ShowDetailsCommand.Execute(null);
        }
    }
}
