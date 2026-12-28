using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vintner.Animation;
using Vintner.Controls;
using Vintner.Services;
using Vintner.ViewModels.Library;

namespace Vintner.Views.Library;

public partial class GameDetailView : UserControl
{
    private GameDetailViewModel? _viewModel;

    public GameDetailView()
    {
        InitializeComponent();
        Tabs.TemplateApplied += (_, e) =>
        {
            _strip = e.NameScope.Find<Panel>("PART_Strip");
            _plate = e.NameScope.Find<Control>("PART_Plate");
        };
        Tabs.AddHandler(RequestBringIntoViewEvent, OnBringIntoView);
        Page.ScrollChanged += (_, _) => PlaceHero();
        Page.LayoutUpdated += (_, _) => PlaceHero();
        HeroPlate.PointerWheelChanged += OnHeroWheel;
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
            _open = IsOverview ? 1 : 0;
            EndMove();
            Page.Offset = default;
            UpdateTint();
            PlaceHero();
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
    private void OnPageSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        _fullHeight = HeroHeight(e.NewSize.Width - 52, e.NewSize.Height + PageHeader);
        PlaceHero();
    }

    /// <summary>The hero as a bar: its 48 px buttons with 18 px around them.</summary>
    internal const double BarHeight = 84;

    private const double PageHeader = 92; // the line above the hero
    private const double StripGap = 12; // between the bar and the tabs pinned under it

    private Panel? _strip;
    private Control? _plate;
    private double _fullHeight = 330;
    private double _open = 1; // 1 on the overview (full artwork), 0 on the other tabs (a bar)
    private object? _move; // the running move; a new one replaces it

    private bool IsOverview => _viewModel is null or { SelectedTabIndex: 0 };

    private double SpaceHeight => BarHeight + ((_fullHeight - BarHeight) * _open);

    /// <summary>
    /// Follows the page: the hero gives up height as fast as the page scrolls until only the bar
    /// is left, which stays; the tabs scroll up to it and stay under it.
    /// </summary>
    private void PlaceHero()
    {
        if (!IsHitTestVisible)
        {
            return; // on its way out
        }

        var space = Math.Round(SpaceHeight, 2);
        var height = Math.Max(BarHeight, space - Page.Offset.Y);
        HeroSpace.Height = space;
        Hero.Height = height;
        HeroBar.Height = _fullHeight - 24; // laid out as in the full hero whatever is left of it, so the title never reflows

        var shrunk = 1 - Math.Clamp((height - BarHeight) / (_fullHeight - BarHeight), 0, 1);
        _shrunk = shrunk;
        double Fade(double start, double end) => Math.Clamp((shrunk - start) / (end - start), 0, 1);

        // The artwork keeps its size and slides up a little (faces are in its upper half) while it gives way to its color.
        HeroArt.Height = _fullHeight;
        HeroArt.Margin = new Thickness(0, (height - _fullHeight) * 0.3, 0, 0);
        HeroTint.Opacity = Fade(0.3, 0.85);
        HeroPicture.IsVisible = HeroTint.Opacity < 1 || _viewModel?.HasHeroImage != true; // else it shines through at the round corners
        HeroInitials.IsVisible = _viewModel?.HasHeroImage != true && shrunk < 1;
        HeroInitials.Opacity = 0.12 * (1 - shrunk) * _initials;
        BarContent.Opacity = Fade(0.55, 1);
        BarContent.IsVisible = shrunk > 0.55;
        BarTitle.MaxWidth = Math.Max(0, Hero.Bounds.Width - HeroActions.Bounds.Width - 66 - 48);

        // A title in text shrinks and moves beside the cover; a logo fades out for the bar's title.
        var logo = _viewModel?.HasLogoImage == true;
        var small = logo ? 0.8 : 0.55;
        var scale = 1 - ((1 - small) * shrunk);
        var drop = (24 - ((BarHeight - (HeroTitleBox.Bounds.Height * small)) / 2)) * shrunk;
        HeroTitleBox.Opacity = logo ? 1 - Fade(0.15, 0.6) : 1;
        HeroTitleBox.RenderTransform = shrunk == 0
            ? null
            : new MatrixTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(logo ? 0 : 30 * shrunk, logo ? 0 : drop));
        PlaceActions();

        if (_strip is not null && _plate is not null)
        {
            // Where the tabs are in the viewport, against where they stop.
            var pinned = Math.Max(0, height + StripGap - (PageContent.Margin.Top + Tabs.Bounds.Y - Page.Offset.Y));
            if (pinned != ((_strip.RenderTransform as TranslateTransform)?.Y ?? 0))
            {
                _strip.RenderTransform = pinned == 0 ? null : new TranslateTransform(0, pinned);
            }

            _plate.Opacity = pinned > 0 ? 1 : 0;
        }
    }

    /// <summary>The scroll position at which the tabs reach the bar, for the hero's present size.</summary>
    private double PinOffset => Math.Max(0, Tabs.Bounds.Y - HeroSpace.Bounds.Height + SpaceHeight - BarHeight - StripGap);

    /// <summary>
    /// Another tab starts at its top: the overview opens the hero, the others fold it to the bar.
    /// Between tabs that are both under the bar nothing above the content moves.
    /// </summary>
    private void OnTabChanged()
    {
        // What scrolling took from the hero becomes part of its fold: nothing moves by that, and the hero no longer
        // depends on a scroll position that a shorter tab cannot keep.
        var height = Math.Max(BarHeight, SpaceHeight - Page.Offset.Y);
        var offset = Math.Max(0, Page.Offset.Y - (SpaceHeight - height));
        _open = Math.Clamp((height - BarHeight) / (_fullHeight - BarHeight), 0, 1);
        double open = IsOverview ? 1 : 0, from = _open;
        var stays = !IsOverview && offset >= PinOffset - 1; // the tabs are under the bar already
        offset = Math.Min(offset, PinOffset);

        if (Choreo.IsInstant(this) || Motion.Reduced || TopLevel.GetTopLevel(this) is not { } top)
        {
            EndMove();
            _open = open;
            Page.Offset = new Vector(0, stays ? offset : 0);
            PlaceHero();
            return;
        }

        var move = _move = new object();
        PageContent.MinHeight = Page.Viewport.Height + offset; // so the new tab, however short, does not end the scrolling at once
        Page.Offset = new Vector(0, offset);
        PlaceHero();
        TimeSpan? started = null; // the time of the first frame, so building the new tab does not eat into the move
        var scrolled = Page.Offset.Y;
        top.RequestAnimationFrame(Frame);

        void Frame(TimeSpan now)
        {
            if (_move != move)
            {
                return;
            }

            var first = started is null;
            started ??= now;
            var progress = (now - started.Value) / Moves.HeroFold.Duration;
            var eased = Moves.HeroFold.Ease(progress);
            var rest = stays ? Math.Min(offset, LongestOffset(open)) : 0;
            _open = from + ((open - from) * eased);
            if (Math.Abs(Page.Offset.Y - scrolled) < 1) // unless the user has scrolled meanwhile
            {
                Page.Offset = new Vector(0, offset + ((rest - offset) * eased));
                scrolled = Page.Offset.Y;
            }

            PlaceHero();
            if (progress < 1 && (first || from != open || Math.Abs(rest - offset) > 0.5))
            {
                top.RequestAnimationFrame(Frame);
            }
            else
            {
                EndMove();
            }
        }
    }

    private void EndMove()
    {
        _move = null;
        PageContent.ClearValue(MinHeightProperty);
    }

    /// <summary>How far the shown tab lets the page scroll with the hero <paramref name="open"/>.</summary>
    private double LongestOffset(double open) => Math.Max(
        0,
        Tabs.Bounds.Y - HeroSpace.Bounds.Height + BarHeight + ((_fullHeight - BarHeight) * open)
            + Tabs.DesiredSize.Height + PageContent.Margin.Bottom - Page.Viewport.Height);

    // The hero lies over the page, so the wheel on it is passed on.
    private void OnHeroWheel(object? sender, PointerWheelEventArgs e)
    {
        var most = Math.Max(0, Page.Extent.Height - Page.Viewport.Height);
        Page.Offset = new Vector(0, Math.Clamp(Page.Offset.Y - (e.Delta.Y * 50), 0, most));
        e.Handled = true;
    }

    // A field reached with the keyboard is scrolled clear of the bar and the tabs, not beneath them.
    private void OnBringIntoView(object? sender, RequestBringIntoViewEventArgs e)
    {
        if (_strip is null || e.TargetObject is not { } target || target == _strip || _strip.IsVisualAncestorOf(target))
        {
            return;
        }

        var covered = BarHeight + StripGap + _strip.Bounds.Height + 16;
        if (e.TargetRect.Height + covered < Page.Viewport.Height)
        {
            e.TargetRect = new Rect(e.TargetRect.X, e.TargetRect.Y - covered, e.TargetRect.Width, e.TargetRect.Height + covered);
        }
    }

    // Without artwork the hero is a gradient of the game's own, and so is the bar.
    private void UpdateTint() =>
        HeroTint.Background = _viewModel?.HeroImage is { } art ? ArtworkColor.Surface(ArtworkColor.Of(art)) : new SolidColorBrush(Colors.Black, 0.45);

    internal CoverFlight CoverFlight => Flight;

    /// <summary>The hero, which a cover flies to and from.</summary>
    internal Border FlightEnd => Hero;

    /// <summary>Whether the hero has given way to its bar: then it is the whole page that goes back into the cover.</summary>
    internal bool IsBar => BarContent.Opacity > 0.5;

    /// <summary>The page closes as one picture, which only moves, shrinks and fades.</summary>
    internal void BecomePicture()
    {
        EndMove();
        IsHitTestVisible = false;
        PageRoot[!Panel.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("VtBgApp"); // the cover beneath only shows as the page fades
        PageRoot.CacheMode = new BitmapCache();
    }

    /// <summary>The picture of the page fills <paramref name="frame"/> (in the coordinates of the page's own place), cut to it.</summary>
    internal void PutPicture(Rect frame, double radius, double opacity)
    {
        var size = Bounds.Size;
        if (size.Width < 1 || size.Height < 1)
        {
            return;
        }

        var scale = Math.Max(frame.Width / size.Width, frame.Height / size.Height);
        var cut = new Rect(0, 0, frame.Width / scale, frame.Height / scale)
            .Translate(new Vector((size.Width - (frame.Width / scale)) / 2, 0)); // its top stays, where the bar is
        RenderTransformOrigin = RelativePoint.TopLeft;
        RenderTransform = new MatrixTransform(
            Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(frame.X - (cut.X * scale), frame.Y));
        Clip = new RectangleGeometry(cut, radius / scale, radius / scale);
        Opacity = opacity;
    }

    /// <summary>The hero comes as a flying cover: only its title and buttons are its own until that is in its place.</summary>
    internal void AwaitCover()
    {
        _coverFlies = true;
        Freeze(true);
        Choreo.Settle(HeroArt);
        Choreo.Settle(HeroTitle);
        Hero.ClipToBounds = false; // its title and buttons are where the cover is
        HeroPlate.Classes.Set("Solid", false);
        HeroPicture.Opacity = 0;
        Arrive(TimeSpan.Zero);
    }

    /// <summary>The page <paramref name="elapsed"/> after the cover has started: its parts follow one after another.</summary>
    internal void Arrive(TimeSpan elapsed)
    {
        var at = 0;
        foreach (var part in Parts())
        {
            var progress = Moves.Follow.At(elapsed - Moves.FollowDelay - (Moves.FollowStagger * at++));
            Put(part, progress, part == BackRow ? 0 : part == HeroBar ? Ride() : (1 - progress) * Moves.FollowRise);
        }

        _initials = HeroBar.Opacity;
        HeroInitials.Opacity = 0.12 * (1 - _shrunk) * _initials;
    }

    /// <summary>The page is closed and its cover flies home: everything else sinks away from where it is.</summary>
    internal Action<TimeSpan> Depart()
    {
        var parts = Parts().Select(p => (Part: p, p.Opacity, Y: (p.RenderTransform as TranslateTransform)?.Y ?? 0)).ToList();
        _coverFlies = true;
        Freeze(true);
        IsHitTestVisible = false;
        HeroPlate.Classes.Set("Solid", false);
        HeroPicture.Opacity = 0;
        _initials = 0;
        HeroInitials.Opacity = 0;
        var tint = HeroTint.Opacity;
        Hero.ClipToBounds = false;
        return elapsed =>
        {
            var gone = Math.Clamp(elapsed / Moves.FollowLeave, 0, 1);
            foreach (var (part, opacity, y) in parts)
            {
                Put(part, opacity * (1 - gone), y + (part == BackRow ? 0 : Moves.FollowSink * gone));
            }

            Put(HeroBar, HeroBar.Opacity, Ride());
            HeroTint.Opacity = tint * (1 - gone);
            BarContent.Opacity = Math.Min(BarContent.Opacity, 1 - gone);
        };
    }

    /// <summary>The cover lies on the hero, which looks the same and takes over.</summary>
    internal void CoverLanded()
    {
        _coverFlies = false;
        Freeze(false);
        _ride = 0;
        Hero.ClipToBounds = true;
        _initials = 1;
        HeroPlate.Classes.Set("Solid", true);
        HeroPicture.ClearValue(OpacityProperty);
        foreach (var part in Parts())
        {
            part.ClearValue(OpacityProperty);
            part.ClearValue(RenderTransformProperty);
        }

        PlaceHero();
    }

    /// <summary>The title and the buttons lie on the flying cover: they keep their distance to its edges. Returns how far down that is from their place.</summary>
    private double Ride()
    {
        if (Hero.TranslatePoint(new Point(Hero.Bounds.Width, Hero.Bounds.Height), Flight) is not { } corner)
        {
            return 0;
        }

        _ride = Flight.Pose.Frame.Right - corner.X;
        PlaceActions();
        return Flight.Pose.Frame.Bottom - corner.Y;
    }

    private void PlaceActions()
    {
        var drop = (24 - ((BarHeight - 48) / 2)) * _shrunk;
        HeroActions.RenderTransform = _shrunk == 0 && _ride == 0 ? null : new TranslateTransform(_ride, drop);
    }

    /// <summary>
    /// The tabs and their content are drawn once and then moved and faded as one picture. It is
    /// what is inside the tab control that is kept: moving a cached element itself redraws it.
    /// </summary>
    private void Freeze(bool frozen)
    {
        foreach (var inside in Tabs.GetVisualChildren())
        {
            inside.CacheMode = frozen ? new BitmapCache() : null;
        }
    }

    private double _ride;
    private bool _coverFlies;
    private double _initials = 1; // how much of the hero's large initials a flying cover leaves
    private double _shrunk;

    /// <summary>What moves on its own when the page arrives, in order: the hero's title and buttons, then downwards.</summary>
    private IEnumerable<Control> Parts() => PageContent.Children.Skip(1).Prepend(HeroBar).Prepend(BackRow);

    private static void Put(Control part, double opacity, double y)
    {
        part.Opacity = opacity;
        if (part.RenderTransform is TranslateTransform move)
        {
            move.Y = y;
        }
        else
        {
            part.RenderTransform = new TranslateTransform(0, y);
        }
    }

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
        if (e.PropertyName == nameof(GameDetailViewModel.SelectedTabIndex))
        {
            OnTabChanged();
        }

        if (e.PropertyName == nameof(GameDetailViewModel.HeroImage))
        {
            Flight.ShowHero(_viewModel?.HeroImage, _viewModel?.IsHeroBlurred == true);
            UpdateTint();
        }

        if (e.PropertyName is nameof(GameDetailViewModel.HeroImage) or nameof(GameDetailViewModel.LogoImage))
        {
            PlaceHero();
        }

        if (e.PropertyName == nameof(GameDetailViewModel.HeroImage) && _viewModel?.HeroImage is not null && !_coverFlies)
        {
            Choreo.Enter(HeroArt, Moves.HeroSettle);
        }

        if (e.PropertyName == nameof(GameDetailViewModel.LogContent) && _viewModel is { IsLogLive: true })
        {
            Dispatcher.UIThread.Post(() => LogScroller.ScrollToEnd(), DispatcherPriority.Background);
        }
    }
}
