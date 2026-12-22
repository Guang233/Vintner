using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Vintner.Animation;

namespace Vintner.Controls;

/// <summary>One layer of wine: filled from a rolling surface down to the bottom.</summary>
public sealed class WineWave : Control
{
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<WineWave, IBrush?>(nameof(Fill));

    static WineWave() => AffectsRender<WineWave>(FillProperty);

    public WineWave() => IsHitTestVisible = false;

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>The mean surface, from the top.</summary>
    public double Level { get; set; }

    public double Swell { get; set; } = 6;

    public double Length { get; set; } = 420;

    /// <summary>Radians per second; negative rolls the other way.</summary>
    public double Speed { get; set; } = 1;

    public double Shift { get; set; }

    internal double Time { get; private set; }

    internal double Boost { get; private set; } = 1;

    internal void Move(double time, double boost)
    {
        Time = time;
        Boost = boost;
        InvalidateVisual();
    }

    internal double SurfaceAt(double x) => Level + (Swell * Boost * (
        Math.Sin((x / Length * Math.Tau) + (Time * Speed) + Shift)
        + (0.4 * Math.Sin((x / (Length * 0.57) * Math.Tau) - (Time * Speed * 1.3)))));

    public override void Render(DrawingContext context)
    {
        const double step = 8;
        var shape = new StreamGeometry();
        using (var path = shape.Open())
        {
            path.BeginFigure(new Point(0, Bounds.Height), isFilled: true);
            for (var x = 0.0; x < Bounds.Width + step; x += step)
            {
                path.LineTo(new Point(x, SurfaceAt(x)));
            }

            path.LineTo(new Point(Bounds.Width + step, Bounds.Height));
            path.EndFigure(isClosed: true);
        }

        context.DrawGeometry(Fill, null, shape);
    }
}

/// <summary>
/// The top of the about page: the mascot floats on wine (docs/06-ui-design.md §4.10). Rolls
/// while it is shown in the active window; a click on the mascot makes waves. Still with
/// reduced motion.
/// </summary>
public sealed class WineHero : Panel
{
    private readonly List<Visual> _watched = [];
    private Window? _window;
    private TimeSpan? _lastFrame;
    private bool _frameRequested;
    private double _time;
    private double _splash;

    internal bool IsRolling => _frameRequested;

    private bool CanMove => IsEffectivelyVisible && _window is not { IsActive: false } && TopLevel.GetTopLevel(this) is not null
        && !Motion.Reduced && !Choreo.IsInstant(this);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        _watched.AddRange(this.GetSelfAndVisualAncestors());
        foreach (var visual in _watched)
        {
            visual.PropertyChanged += OnSurroundingsChanged;
        }

        RequestFrame();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        foreach (var visual in _watched)
        {
            visual.PropertyChanged -= OnSurroundingsChanged;
        }

        _watched.Clear();
        _window = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Source is Mascot)
        {
            _splash = 1.6;
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        Float();
        return size;
    }

    private void OnSurroundingsChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty || e.Property == WindowBase.IsActiveProperty)
        {
            RequestFrame();
        }
    }

    private void RequestFrame()
    {
        if (!_frameRequested && CanMove)
        {
            _frameRequested = true;
            _lastFrame = null;
            TopLevel.GetTopLevel(this)!.RequestAnimationFrame(OnFrame);
        }
    }

    private void OnFrame(TimeSpan now)
    {
        if (!CanMove)
        {
            _frameRequested = false;
            return;
        }

        var passed = Math.Min((now - (_lastFrame ?? now)).TotalSeconds, 0.05);
        _lastFrame = now;
        _time += passed;
        _splash *= Math.Exp(-1.4 * passed);
        foreach (var wave in Children.OfType<WineWave>())
        {
            wave.Move(_time, 1 + _splash);
        }

        Float();
        TopLevel.GetTopLevel(this)!.RequestAnimationFrame(OnFrame);
    }

    /// <summary>The mascot rides on the front layer: up and down with it, and leaning along its slope.</summary>
    private void Float()
    {
        if (Children.OfType<Mascot>().FirstOrDefault() is not { } mascot || Children.OfType<WineWave>().LastOrDefault() is not { } wave)
        {
            return;
        }

        var x = mascot.Bounds.Center.X;
        var slope = (wave.SurfaceAt(x + 40) - wave.SurfaceAt(x - 40)) / 80;
        mascot.RenderTransform = new MatrixTransform(
            Matrix.CreateRotation(Math.Atan(slope) * 0.8) * Matrix.CreateTranslation(0, wave.SurfaceAt(x) - wave.Level));
    }
}
