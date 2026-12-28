using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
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
        Loaded += (_, _) => PrepareLater();
        DataContextChanged += (_, _) => Attach(DataContext as LibraryPageViewModel);
        GridScroller.SizeChanged += (_, _) => FitCovers();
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

    /// <summary>
    /// How much wider the page is about to become (the sidebar is moving). The covers are laid out
    /// for that width at once and glide there; following the sidebar they would change their size
    /// every frame and jump whenever another column fits.
    /// </summary>
    internal double WidthToCome { get; set; }

    private int _columns;

    /// <summary>Lays the covers out for the space there is, or is going to be.</summary>
    internal void FitCovers()
    {
        var available = GridScroller.Bounds.Width - GridScroller.Padding.Left - GridScroller.Padding.Right + WidthToCome;
        var fitted = GridRepeater.Width; // NaN at first
        if (GridScroller.Bounds.Width <= 0 || available <= 0 || Math.Abs(available - fitted) < (WidthToCome == 0 ? 0.01 : 2))
        {
            return; // on the way the sum differs by the rounding of its parts
        }

        var width = CoverWidthFor(available);
        var columns = Math.Max(1, (int)((available + CoverGap) / (width + CoverGap)));
        if (_columns > 0 && (columns != _columns || Math.Abs(available - fitted) > 40) && CanFly && GridScroller.IsEffectivelyVisible
            && DateTime.UtcNow >= _dealUntil && (DetailView is null || DetailView == _spare))
        {
            Reflow(_columns, columns);
        }

        _columns = columns;
        GridRepeater.Width = available;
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

    private EventHandler? _reflow;

    // Notes where the covers are now, and once they are laid out anew has them glide from there.
    // The first game in view stays in the first row in view.
    private void Reflow(int columnsBefore, int columns)
    {
        GridRepeater.LayoutUpdated -= _reflow;
        var before = new Dictionary<object, (int Index, Point At, double Width)>(ReferenceEqualityComparer.Instance);
        var scrolled = GridScroller.Offset.Y;
        var first = int.MaxValue;
        foreach (var card in GridRepeater.Children)
        {
            var index = GridRepeater.GetElementIndex(card);
            if (index < 0 || card.Bounds.Width <= 0 || card.DataContext is not { } game)
            {
                continue;
            }

            var moved = card.RenderTransform?.Value ?? Matrix.Identity; // still on its way from the last time
            before[game] = (index, card.Bounds.Position + new Point(moved.M31, moved.M32 - scrolled), card.Bounds.Width * moved.M11);
            if (scrolled > 0 && card.Bounds.Center.Y > scrolled)
            {
                first = Math.Min(first, index);
            }
        }

        var anchor = first == int.MaxValue ? 0 : first / columns;
        var anchorY = first == int.MaxValue ? 0 : GridRepeater.TryGetElement(first)!.Bounds.Y - scrolled;
        var pitchBefore = GridRepeater.Children.Select(c => c.Bounds.Height).DefaultIfEmpty().Max() + CoverGap; // every card is as high as the others
        var placed = first == int.MaxValue;
        _reflow = (_, _) =>
        {
            var pitch = GridRepeater.Children.Select(c => c.Bounds.Height).DefaultIfEmpty().Max() + CoverGap;
            if (!placed)
            {
                placed = true;
                var offset = Math.Max(0, (anchor * pitch) - anchorY);
                if (Math.Abs(offset - GridScroller.Offset.Y) > 0.5)
                {
                    GridScroller.Offset = new Vector(0, offset);
                    GridScroller.InvalidateArrange();
                    return; // the covers there are laid out next
                }
            }

            GridRepeater.LayoutUpdated -= _reflow;
            var cards = GridRepeater.Children
                .Select(card => (Card: card, Index: GridRepeater.GetElementIndex(card)))
                .Where(c => c.Index >= 0 && c.Card.Bounds.Width > 0 && c.Card.DataContext is not null);
            foreach (var row in cards.GroupBy(c => (int)Math.Round((c.Card.Bounds.Y / pitch) - anchor)))
            {
                // Rows are told by where they are: after a long jump the grid may not begin them at a multiple of the columns.
                bool Stays(object game) => before.TryGetValue(game, out var old) && (int)Math.Round((old.At.Y - anchorY) / pitchBefore) == row.Key;
                var neighbour = row.FirstOrDefault(c => Stays(c.Card.DataContext!)).Card is { } one ? before[one.DataContext!] : default;
                foreach (var (card, index) in row)
                {
                    var stays = Stays(card.DataContext!);
                    var at = card.Bounds.Position - new Point(0, GridScroller.Offset.Y);
                    if (neighbour.Width == 0)
                    {
                        // A row of other games: more columns bring them from the right, fewer from the left.
                        Choreo.Enter(card, Moves.ReflowRow with { X = (columns >= columnsBefore ? 1 : -1) * (card.Bounds.Width + CoverGap) });
                        continue;
                    }

                    // One from another row comes in at the end, in step with the row as if it had always been part of it.
                    var from = stays ? before[card.DataContext!].At : neighbour.At + new Point((index - neighbour.Index) * (neighbour.Width + CoverGap), 0);
                    var scale = neighbour.Width / card.Bounds.Width; // an entrance scales its offset too
                    Choreo.Enter(card, (stays ? Moves.Reflow : Moves.ReflowRow) with { X = (from.X - at.X) / scale, Y = (from.Y - at.Y) / scale, Scale = scale });
                }
            }
        };
        GridRepeater.LayoutUpdated += _reflow;
    }

    private void Attach(LibraryPageViewModel? library)
    {
        if (_library is not null)
        {
            _library.Dealt -= OnDealt;
            _library.PropertyChanged -= OnLibraryChanged;
        }

        _library = library;
        if (library is not null)
        {
            library.Dealt += OnDealt;
            library.PropertyChanged += OnLibraryChanged;
        }

        StopFlights();
        ShowDetail(library?.Detail);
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

    /// <summary>A page made before it is asked for: building one takes long enough to be felt between the click and the first frame.</summary>
    internal GameDetailView? Spare => _spare;

    /// <summary>The flight of a page that closes as a whole.</summary>
    internal CoverFlight PageFlight => HomeFlight;

    private GameDetailView? _spare;
    private IDisposable? _preparing;

    private GameDetailView? DetailView => DetailHost.Content as GameDetailView;

    private bool CanFly => IsLoaded && IsEffectivelyVisible && !Motion.Reduced && !Choreo.IsInstant(this);

    // Built, styled and laid out while nothing else happens, but without a game and never drawn.
    // A page is not used for a second game: its fields could write one game's values into the other.
    private void PrepareLater()
    {
        _preparing?.Dispose();
        _preparing = Avalonia.Threading.DispatcherTimer.RunOnce(
            () =>
            {
                if (_spare is not null || DetailHost.Content is not null || !CanFly)
                {
                    return;
                }

                DetailHost.Content = _spare = new GameDetailView { DataContext = null };
                DetailHost.IsVisible = true;
                DetailHost.UpdateLayout();
                DetailHost.IsVisible = false;
                DetailHost.Content = null; // before it counts as loaded: that is for when it has a game (AutomationNames reads its texts then)
            },
            TimeSpan.FromMilliseconds(400),
            Avalonia.Threading.DispatcherPriority.ApplicationIdle);
    }

    private void ShowDetail(GameDetailViewModel? detail)
    {
        LibraryRoot.IsVisible = detail is null;
        DetailHost.IsVisible = detail is not null;
        if (detail is null)
        {
            DetailHost.Content = null;
            PrepareLater();
            return;
        }

        var view = _spare ?? new GameDetailView();
        _spare = null;
        view.DataContext = detail;
        DetailHost.Content = view;
    }

    // Opening a game brings its page forward, going back settles the library into place; the
    // game's cover, where the library shows it, travels between the two.
    private void OnLibraryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LibraryPageViewModel.HasDetail) || _library is null)
        {
            return;
        }

        if (_library.Detail is { } detail)
        {
            StopFlights();
            var cover = LibraryRoot.IsVisible && CanFly ? CoverOf(detail.Item) : null;
            var from = cover is null ? null : PoseOf(cover, 0);
            ShowDetail(detail);
            if (cover is not null && from is { } pose)
            {
                Open(detail, DetailView!, cover, pose);
            }
            else if (IsLoaded)
            {
                Choreo.Enter(DetailHost, Moves.DetailOpen);
            }

            return;
        }

        if (!CanFly || DetailView is not { DataContext: GameDetailViewModel closed } view || !Return(closed, view))
        {
            StopFlights();
            ShowDetail(null);
            if (IsLoaded)
            {
                Choreo.Enter(LibraryRoot, Moves.LibraryReturn);
            }
        }
    }

    private void Open(GameDetailViewModel detail, GameDetailView view, Border cover, FlightPose from)
    {
        LibraryRoot.IsVisible = true;
        FreezeLibrary();
        Choreo.Settle(LibraryRoot);
        DetailHost.UpdateLayout();
        view.AwaitCover();
        _away = cover;
        cover.Opacity = 0;
        var parts = PageParts;
        view.CoverFlight.Fly(
            LookOf(detail), from,
            () => PoseOf(view.FlightEnd, 1),
            Moves.CoverOpen, parts,
            elapsed =>
            {
                view.Arrive(elapsed);
                PutLibrary(from, 1 - (elapsed / Moves.LibraryLeave), Moves.CoverOpen.At(elapsed));
                LibraryRoot.IsVisible = elapsed < Moves.LibraryLeave;
            },
            () =>
            {
                view.CoverLanded();
                RestLibrary();
                LibraryRoot.IsVisible = _library?.HasDetail != true;
            });
    }

    /// <summary>Until the last part of the page is in place, which is after the cover.</summary>
    private static TimeSpan PageParts => Moves.FollowDelay + (Moves.FollowStagger * 4) + Moves.Follow.Duration;

    private bool Return(GameDetailViewModel detail, GameDetailView view)
    {
        if (!view.CoverFlight.IsFlying && view.IsBar)
        {
            return ReturnWhole(detail, view);
        }

        // Closed while still opening, it turns round where it is.
        var pose = view.CoverFlight.IsFlying ? view.CoverFlight.Pose : PoseOf(view.FlightEnd, 1);
        var shown = LibraryRoot.IsVisible ? Stage.Opacity : 0;
        var depart = view.Depart();
        view.CoverFlight.Stop(keep: true);

        if (pose is not { } from || HomeOf(detail.Item) is not { } home)
        {
            return false;
        }

        view.CoverFlight.Fly(
            LookOf(detail), from,
            () => home,
            Moves.CoverReturn, Moves.CoverReturn.Duration,
            elapsed =>
            {
                depart(elapsed);
                var progress = Moves.CoverReturn.At(elapsed);
                PutLibrary(home, shown + ((1 - shown) * Math.Min(1, progress * 1.6)), 1 - progress);
            },
            () =>
            {
                RestLibrary();
                if (_library?.HasDetail != true)
                {
                    ShowDetail(null);
                }
            });
        return true;
    }

    /// <summary>
    /// A page whose hero is only a bar has no picture that could fly home. The page itself does: it
    /// shrinks as one card into the game's place in the library and becomes the cover on the way.
    /// </summary>
    private bool ReturnWhole(GameDetailViewModel detail, GameDetailView view)
    {
        if (PoseOf(view, 0) is not { } page || HomeOf(detail.Item) is not { } home)
        {
            return false;
        }

        Choreo.Settle(DetailHost);
        view.BecomePicture();
        HomeFlight.Fly(
            LookOf(detail), page with { Radius = Moves.PageCorner },
            () => home,
            Moves.PageReturn, Moves.PageReturn.Duration,
            elapsed =>
            {
                var progress = Moves.PageReturn.At(elapsed);
                var pose = HomeFlight.Pose;
                view.PutPicture(pose.Frame.Translate(-page.Frame.Position), pose.Radius, 1 - Math.Clamp((progress - 0.12) / 0.48, 0, 1));
                HomeFlight.Lift = Math.Clamp(progress * 8, 0, 1) * (1 - progress);
                PutLibrary(home, progress * 1.6, 1 - progress);
            },
            () =>
            {
                RestLibrary();
                if (_library?.HasDetail != true)
                {
                    ShowDetail(null);
                }
            });
        return true;
    }

    /// <summary>Brings the library back for a cover to come home to: where that is, or null if it is not in view.</summary>
    private FlightPose? HomeOf(GameItemViewModel item)
    {
        Choreo.Settle(LibraryRoot);
        LibraryRoot.IsVisible = true;
        RestLibrary();
        LibraryRoot.UpdateLayout(); // the window may have changed its size since the library was last shown
        if (CoverOf(item) is not { } cover || PoseOf(cover, 0) is not { } home)
        {
            return null;
        }

        _away = cover;
        cover.Opacity = 0;
        FreezeLibrary();
        return home;
    }

    private void StopFlights()
    {
        DetailView?.CoverFlight.Stop();
        HomeFlight.Stop();
    }

    /// <summary>The library around a flying cover: <paramref name="closer"/> 0 is in place, 1 is as near as it comes.</summary>
    private void PutLibrary(FlightPose around, double opacity, double closer)
    {
        Stage.Opacity = Math.Clamp(opacity, 0, 1);
        var scale = 1 + ((Moves.LibraryCloser - 1) * closer);
        Stage.RenderTransformOrigin = new RelativePoint(around.Frame.Center, RelativeUnit.Absolute);
        Stage.RenderTransform = new ScaleTransform(scale, scale);
    }

    private Border? _away; // the cover that flies; there is only one of it

    /// <summary>
    /// While it is scaled and faded the library is one picture on the GPU instead of a hundred
    /// covers, shadows and texts drawn again every frame. The picture is redrawn when the cached
    /// element itself moves or fades, so its parent (the stage) does that. A card under the pointer would play its
    /// hover in it and have the picture redrawn, so the pointer waits as well.
    /// </summary>
    private void FreezeLibrary()
    {
        LibraryRoot.IsHitTestVisible = false;
        LibraryRoot.CacheMode = new BitmapCache();
    }

    private void RestLibrary()
    {
        LibraryRoot.ClearValue(CacheModeProperty);
        _away?.ClearValue(OpacityProperty);
        _away = null;
        Stage.ClearValue(OpacityProperty);
        Stage.ClearValue(RenderTransformProperty);
        Stage.ClearValue(RenderTransformOriginProperty);
        LibraryRoot.ClearValue(IsHitTestVisibleProperty);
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
        part.Bounds.Width > 0 && part.TransformToVisual(this) is { } matrix
            ? new FlightPose(new Rect(part.Bounds.Size).TransformToAABB(matrix), (part as Border)?.CornerRadius.TopLeft ?? 0, hero)
            : null;

    private static FlightLook LookOf(GameDetailViewModel detail)
    {
        var item = detail.Item;
        return new(item.CoverBrush, item.CoverImage, item.IsCoverBlurred, item.Initials, item.HeroBrush, detail.HeroImage, detail.IsHeroBlurred);
    }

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
