using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Vintner.Animation;

namespace Vintner.Controls;

/// <summary>
/// The selection "drop" of lists, tabs and segmented controls (docs/06-ui-design.md §2.1, §6):
/// one tinted shape behind the selected item that flows to the next selection instead of each
/// item fading on its own. Place it in the template of a <see cref="SelectingItemsControl"/>,
/// behind the items presenter and in the same panel; it follows the selected container and
/// takes the container's corner radius.
/// </summary>
/// <remarks>
/// Each edge is a spring of its own. The edge on the side the drop moves to uses the snappy
/// spring and the other edge the bouncy one, so the drop first stretches over the new item and
/// then contracts onto it. The springs are integrated frame by frame, so a new selection during
/// a move continues from the current position and velocity.
/// </remarks>
public sealed class SelectionDrop : Control
{
    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<SelectionDrop, IBrush?>(nameof(Fill));

    private const double MaxStep = 1 / 240.0;
    private const double RestDistance = 0.05;
    private const double RestVelocity = 0.5;

    private readonly Edge[] _edges = [new(), new(), new(), new()]; // left, top, right, bottom
    private SelectingItemsControl? _owner;
    private CornerRadius _radius;
    private bool _visible;
    private bool _animateNext;
    private bool _frameRequested;
    private TimeSpan? _lastFrame;

    static SelectionDrop()
    {
        AffectsRender<SelectionDrop>(FillProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<SelectionDrop>(false);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>The drop's current rectangle, or null while nothing is selected.</summary>
    public Rect? Current => _visible ? new Rect(new Point(_edges[0].X, _edges[1].X), new Point(_edges[2].X, _edges[3].X)) : null;

    /// <summary>True while the drop is moving to the selected item.</summary>
    public bool IsMoving => _frameRequested;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _owner = TemplatedParent as SelectingItemsControl;
        if (_owner is null)
        {
            return;
        }

        _owner.SelectionChanged += OnSelectionChanged;
        LayoutUpdated += OnLayoutUpdated;
        _visible = false;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_owner is not null)
        {
            _owner.SelectionChanged -= OnSelectionChanged;
        }

        LayoutUpdated -= OnLayoutUpdated;
        _owner = null;
        _frameRequested = false;
        _lastFrame = null;
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e) => _animateNext = _visible;

    // Runs after every layout pass, so the drop also follows items that resize or move.
    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        var target = FindTarget(out var radius);
        if (target is null)
        {
            if (_visible)
            {
                _visible = false;
                InvalidateVisual();
            }

            return;
        }

        _radius = radius;
        var rect = target.Value;
        if (!_visible)
        {
            Snap(rect);
            return;
        }

        if (_edges[0].Target.Equals(rect.Left) && _edges[1].Target.Equals(rect.Top) &&
            _edges[2].Target.Equals(rect.Right) && _edges[3].Target.Equals(rect.Bottom))
        {
            return;
        }

        if (Motion.Reduced)
        {
            Snap(rect); // no stretching with reduced motion
        }
        else if (_animateNext || _frameRequested)
        {
            _animateNext = false;
            MoveTo(rect);
        }
        else
        {
            Snap(rect); // resized or scrolled, not a new selection
        }
    }

    private Rect? FindTarget(out CornerRadius radius)
    {
        radius = default;
        if (_owner is null || _owner.SelectedIndex < 0)
        {
            return null;
        }

        if (_owner.ContainerFromIndex(_owner.SelectedIndex) is not Control container || !container.IsEffectivelyVisible)
        {
            return null;
        }

        if (container.TranslatePoint(default, this) is not { } origin)
        {
            return null;
        }

        radius = container is TemplatedControl templated ? templated.CornerRadius : default;
        return new Rect(origin, container.Bounds.Size);
    }

    private void Snap(Rect rect)
    {
        _edges[0].Reset(rect.Left);
        _edges[1].Reset(rect.Top);
        _edges[2].Reset(rect.Right);
        _edges[3].Reset(rect.Bottom);
        _visible = true;
        _frameRequested = false;
        _lastFrame = null;
        _animateNext = false;
        InvalidateVisual();
    }

    private void MoveTo(Rect rect)
    {
        var current = Current!.Value;
        SetAxis(_edges[0], _edges[2], rect.Left, rect.Right, rect.Center.X - current.Center.X);
        SetAxis(_edges[1], _edges[3], rect.Top, rect.Bottom, rect.Center.Y - current.Center.Y);
        RequestFrame();
    }

    // The edge on the side of the movement leads on the snappy spring; the other trails on the bouncy one.
    private static void SetAxis(Edge start, Edge end, double startTarget, double endTarget, double movement)
    {
        start.Target = startTarget;
        end.Target = endTarget;
        if (Math.Abs(movement) < 0.5)
        {
            start.Spring = Springs.Snappy;
            end.Spring = Springs.Snappy;
            return;
        }

        start.Spring = movement > 0 ? Springs.Bouncy : Springs.Snappy;
        end.Spring = movement > 0 ? Springs.Snappy : Springs.Bouncy;
    }

    private void RequestFrame()
    {
        if (_frameRequested)
        {
            return;
        }

        if (TopLevel.GetTopLevel(this) is not { } topLevel)
        {
            Snap(new Rect(new Point(_edges[0].Target, _edges[1].Target), new Point(_edges[2].Target, _edges[3].Target)));
            return;
        }

        _frameRequested = true;
        topLevel.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan time)
    {
        if (!_frameRequested)
        {
            return;
        }

        _frameRequested = false;

        // The first frame of a move only records the time; long gaps (a stalled window) are capped.
        var elapsed = _lastFrame is { } last ? Math.Min((time - last).TotalSeconds, 1 / 20.0) : 0;
        _lastFrame = time;
        Advance(elapsed);
        InvalidateVisual();

        if (_edges.All(edge => edge.AtRest))
        {
            foreach (var edge in _edges)
            {
                edge.Reset(edge.Target);
            }

            _lastFrame = null;
            return;
        }

        RequestFrame();
    }

    /// <summary>Advances the springs by <paramref name="seconds"/> (frames call this; tests may too).</summary>
    internal void Advance(double seconds)
    {
        while (seconds > 0)
        {
            var step = Math.Min(seconds, MaxStep);
            foreach (var edge in _edges)
            {
                edge.Step(step);
            }

            seconds -= step;
        }
    }

    public override void Render(DrawingContext context)
    {
        if (!_visible || Fill is not { } fill || Current is not { } rect || rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        // Corner radii of pills (9999) are limited to half the shorter side.
        var max = Math.Min(rect.Width, rect.Height) / 2;
        var radius = new CornerRadius(
            Math.Min(_radius.TopLeft, max), Math.Min(_radius.TopRight, max),
            Math.Min(_radius.BottomRight, max), Math.Min(_radius.BottomLeft, max));
        context.DrawRectangle(fill, null, new RoundedRect(rect, radius));
    }

    private sealed class Edge
    {
        public double X;
        public double Velocity;
        public double Target;
        public SpringCurve Spring = Springs.Snappy;

        public bool AtRest => Math.Abs(X - Target) < RestDistance && Math.Abs(Velocity) < RestVelocity;

        public void Reset(double value)
        {
            X = value;
            Target = value;
            Velocity = 0;
        }

        // Semi-implicit Euler on a unit mass: stable for these stiffnesses at 240 steps per second.
        public void Step(double dt)
        {
            var acceleration = -Spring.Stiffness * (X - Target) - Spring.Damping * Velocity;
            Velocity += acceleration * dt;
            X += Velocity * dt;
        }
    }
}
