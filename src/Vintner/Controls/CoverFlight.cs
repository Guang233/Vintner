using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Vintner.Animation;

namespace Vintner.Controls;

/// <summary>Where a <see cref="CoverFlight"/> is: its frame, its corners, and how much it is the hero (1) rather than the cover (0).</summary>
public readonly record struct FlightPose(Rect Frame, double Radius, double Hero);

/// <summary>The pictures of a <see cref="CoverFlight"/>; without artwork the game's own gradients and initials.</summary>
public sealed record FlightLook(IBrush CoverBrush, Bitmap? Cover, bool BlurCover, string Initials, IBrush HeroBrush, Bitmap? Hero, bool BlurHero);

/// <summary>
/// The layer on which a game's cover travels between the library and the hero of its page.
/// The frame changes its shape while the pictures in it fill it
/// without being squeezed, and the cover dissolves into the hero on the way.
/// </summary>
public sealed class CoverFlight : Canvas
{
    private readonly Border _frame;
    private readonly Border _coverLayer;
    private readonly Image _cover = new() { Stretch = Stretch.UniformToFill };
    private readonly Image _hero = new() { Stretch = Stretch.UniformToFill };
    private readonly Border _shade = new() // the hero's own (GameDetailView), so nothing changes when it takes over
    {
        Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.35), new GradientStop(Color.FromArgb(0x8C, 0, 0, 0), 1) },
        },
    };

    private readonly TextBlock _initials = new()
    {
        FontWeight = FontWeight.Bold,
        Foreground = Brushes.White,
        Opacity = 0.85,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private readonly Border _shadow = new() { Opacity = 0 };
    private object? _flight; // the running flight; a new one replaces it
    private Action? _finish;
    private IBrush? _heroBrush;

    public CoverFlight()
    {
        IsHitTestVisible = false;
        IsVisible = false;
        UseLayoutRounding = false; // each edge snapping to whole pixels by itself makes a slow frame shiver
        _coverLayer = new Border { Child = new Panel { Children = { _initials, _cover } } };
        _frame = new Border { ClipToBounds = true, Child = new Panel { Children = { _hero, _shade, _coverLayer } } };
        _shadow[!Border.BoxShadowProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("VtShadowFloat");
        Children.Add(_shadow);
        Children.Add(_frame);
        DetachedFromVisualTree += (_, _) => Stop();
    }

    /// <summary>Tests step through a flight with their own clock; otherwise it follows the time of each frame.</summary>
    internal TimeProvider? Clock { get; set; }

    public bool IsFlying => _flight is not null;

    public FlightPose Pose { get; private set; }

    /// <summary>How much of a floating card's shadow it casts, 0 to 1.</summary>
    public double Lift
    {
        get => _shadow.Opacity;
        set => _shadow.Opacity = value;
    }

    /// <summary>The hero's artwork may arrive while the cover is on its way.</summary>
    public void ShowHero(Bitmap? hero, bool blur)
    {
        _hero.Source = hero;
        _hero.Effect = blur ? new BlurEffect { Radius = 28 } : null;
        // Each layer fades on its own, so a gradient under a picture would shine through it.
        _frame.Background = hero is null || blur ? _heroBrush : null;
    }

    /// <summary>Flies from <paramref name="from"/> to wherever <paramref name="target"/> is; it is asked every frame, since pages lay out and scroll meanwhile.</summary>
    /// <param name="length">How long to go on: at least the curve's own time, longer if what follows the cover takes longer.</param>
    /// <param name="tick">Called every frame, once the cover is placed, with the time since the first.</param>
    /// <param name="finish">Always called once, also when the flight is stopped on its way.</param>
    public void Fly(FlightLook look, FlightPose from, Func<FlightPose?> target, GlideCurve curve, TimeSpan length, Action<TimeSpan> tick, Action finish)
    {
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(curve);
        ArgumentNullException.ThrowIfNull(tick);
        Stop();
        _finish = finish;
        var flight = _flight = new object();
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            Stop();
            return;
        }

        _heroBrush = look.HeroBrush;
        _coverLayer.Background = look.Cover is null || look.BlurCover ? look.CoverBrush : null;
        _cover.Source = look.Cover;
        _cover.Effect = look.BlurCover ? new BlurEffect { Radius = 28 } : null;
        _initials.Text = look.Initials;
        _initials.IsVisible = look.Cover is null;
        ShowHero(look.Hero, look.BlurHero);
        IsVisible = true;
        Place(from);
        tick(TimeSpan.Zero);

        TimeSpan? started = null; // the first frame: laying out the new page must not eat the beginning
        top.RequestAnimationFrame(Frame);

        void Frame(TimeSpan now)
        {
            if (_flight != flight)
            {
                return;
            }

            // The time the frame is for, not the time this code runs: that is what makes the steps even.
            now = Clock is { } clock ? clock.GetElapsedTime(0) : now;
            started ??= now;
            var elapsed = now - started.Value;
            if (target() is not { } to)
            {
                Stop();
                return;
            }

            var progress = curve.At(elapsed);
            Place(new FlightPose(
                new Rect(
                    Between(from.Frame.X, to.Frame.X, progress),
                    Between(from.Frame.Y, to.Frame.Y, progress),
                    Math.Max(1, Between(from.Frame.Width, to.Frame.Width, progress)),
                    Math.Max(1, Between(from.Frame.Height, to.Frame.Height, progress))),
                Between(from.Radius, to.Radius, progress),
                Between(from.Hero, to.Hero, progress)));
            tick(elapsed);
            if (elapsed >= length)
            {
                Stop();
                return;
            }

            top.RequestAnimationFrame(Frame);
        }
    }

    /// <param name="keep">Without telling the flight's owner, who is about to start another from here.</param>
    public void Stop(bool keep = false)
    {
        if (_flight is null)
        {
            return;
        }

        if (keep)
        {
            _finish = null;
        }

        _flight = null;
        IsVisible = false;
        _cover.Source = null;
        _hero.Source = null;
        var finish = _finish;
        _finish = null;
        finish?.Invoke();
    }

    private void Place(FlightPose pose)
    {
        Pose = pose;
        SetLeft(_frame, pose.Frame.X);
        SetTop(_frame, pose.Frame.Y);
        _frame.Width = pose.Frame.Width;
        _frame.Height = pose.Frame.Height;
        _frame.CornerRadius = new CornerRadius(pose.Radius);
        SetLeft(_shadow, pose.Frame.X);
        SetTop(_shadow, pose.Frame.Y);
        _shadow.Width = pose.Frame.Width;
        _shadow.Height = pose.Frame.Height;
        _shadow.CornerRadius = _frame.CornerRadius;
        _initials.FontSize = Math.Max(1, Math.Min(pose.Frame.Width, pose.Frame.Height) * 0.31);
        // The cover is gone before the frame is so wide that only a strip of it would show.
        _coverLayer.Opacity = 1 - Math.Clamp((pose.Hero - 0.1) / 0.45, 0, 1);
        _shade.Opacity = Math.Clamp((pose.Hero - 0.4) / 0.6, 0, 1);
        _coverLayer.IsVisible = _coverLayer.Opacity > 0;
    }

    private static double Between(double from, double to, double progress) => from + ((to - from) * progress);
}
