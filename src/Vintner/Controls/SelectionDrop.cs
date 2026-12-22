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
/// a move continues from the current position and velocity. When the items panel has groups
/// (<see cref="IItemGroups"/>), the drop does not cross the space between them: it fades out in
/// one group while a new one enters the other.
/// </remarks>
public sealed class SelectionDrop : Control
{
    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<SelectionDrop, IBrush?>(nameof(Fill));

    private const double MaxStep = 1 / 240.0;
    private const double RestDistance = 0.05;
    private const double RestVelocity = 0.5;

    private SelectingItemsControl? _owner;
    private Shape? _shape; // null while nothing is selected
    private Shape? _leaving; // fading out in the group the selection left
    private int _index; // of the item the shape belongs to
    private CornerRadius _radius;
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
    public Rect? Current => _shape?.Current;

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
        Clear();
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

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e) => _animateNext = _shape is not null;

    // Runs after every layout pass, so the drop also follows items that resize or move.
    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (FindTarget(out var radius) is not { } rect)
        {
            if (_shape is not null)
            {
                Clear();
                InvalidateVisual();
            }

            return;
        }

        var index = _owner!.SelectedIndex;
        var changesGroup = _owner.ItemsPanelRoot is IItemGroups groups && !groups.InSameGroup(_index, index);
        _index = index;
        _radius = radius;
        if (_shape is null)
        {
            Snap(rect);
            return;
        }

        if (_shape.Target == rect)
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
            if (changesGroup)
            {
                HandOver(_shape, rect);
            }
            else
            {
                _shape.FlowTo(rect);
            }

            RequestFrame();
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

    private void Clear()
    {
        _shape = null;
        _leaving = null;
    }

    private void Snap(Rect rect)
    {
        _shape = new Shape(rect);
        _leaving = null;
        _frameRequested = false;
        _lastFrame = null;
        _animateNext = false;
        InvalidateVisual();
    }

    private void HandOver(Shape shape, Rect rect)
    {
        var entrance = rect.Y > shape.Current.Y ? Moves.SelectionDown : Moves.SelectionUp;
        shape.Leave(entrance);
        _leaving = shape;
        _shape = Shape.Enter(rect, entrance);
    }

    /// <summary>Only <see cref="Advance"/> moves the drop, not the clock: tests on a busy machine need that.</summary>
    internal bool ManualFrames { get; set; }

    private void RequestFrame()
    {
        if (ManualFrames)
        {
            return;
        }

        if (_frameRequested)
        {
            return;
        }

        if (TopLevel.GetTopLevel(this) is not { } topLevel)
        {
            Snap(_shape!.Target);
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

        if (_leaving is null && _shape is null or { AtRest: true })
        {
            _shape?.Settle();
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
            _shape?.Step(step);
            _leaving?.Step(step);
            seconds -= step;
        }

        if (_leaving is { Opacity: <= 0 })
        {
            _leaving = null;
        }
    }

    public override void Render(DrawingContext context)
    {
        if (Fill is { } fill)
        {
            _leaving?.Render(context, fill, _radius);
            _shape?.Render(context, fill, _radius);
        }
    }

    /// <summary>A rectangle with each edge on a spring, and a fade.</summary>
    private sealed class Shape
    {
        private readonly Edge _left = new();
        private readonly Edge _top = new();
        private readonly Edge _right = new();
        private readonly Edge _bottom = new();
        private readonly Edge[] _edges;
        private double _fadePerSecond;

        public Shape(Rect rect)
        {
            _edges = [_left, _top, _right, _bottom];
            Target = rect;
            Settle();
        }

        public Rect Current => new(new Point(_left.X, _top.X), new Point(_right.X, _bottom.X));

        public Rect Target { get; private set; }

        public double Opacity { get; private set; } = 1;

        public bool AtRest => Opacity >= 1 && _edges.All(edge => edge.AtRest);

        /// <summary>A new shape that plays <paramref name="entrance"/> onto <paramref name="rect"/>.</summary>
        public static Shape Enter(Rect rect, Entrance entrance)
        {
            var start = Scale(rect, entrance.Scale).Translate(new Vector(entrance.X, entrance.Y));
            var shape = new Shape(start) { Opacity = entrance.Opacity, _fadePerSecond = 1 / entrance.Fade.TotalSeconds };
            shape.MoveTo(rect, SpringOf(entrance));
            return shape;
        }

        /// <summary>The counterpart of <see cref="Enter"/>: shrinks and fades out in place.</summary>
        public void Leave(Entrance entrance)
        {
            _fadePerSecond = -1 / entrance.Fade.TotalSeconds;
            MoveTo(Scale(Current, entrance.Scale), SpringOf(entrance));
        }

        /// <summary>The drop is simulated, not played along a curve, so its entrances have to be springs.</summary>
        private static SpringCurve SpringOf(Entrance entrance) => (SpringCurve)entrance.Curve;

        /// <summary>Stretches towards <paramref name="rect"/>, then contracts onto it.</summary>
        public void FlowTo(Rect rect)
        {
            var movement = rect.Center - Current.Center;
            MoveTo(rect, Springs.Snappy);

            // The edge on the side of the movement leads on the snappy spring; the other trails on the bouncy one.
            Trail(_left, _right, movement.X);
            Trail(_top, _bottom, movement.Y);
        }

        /// <summary>Ends the movement exactly on the target.</summary>
        public void Settle()
        {
            _left.Reset(Target.Left);
            _top.Reset(Target.Top);
            _right.Reset(Target.Right);
            _bottom.Reset(Target.Bottom);
        }

        public void Step(double dt)
        {
            foreach (var edge in _edges)
            {
                edge.Step(dt);
            }

            Opacity = Math.Clamp(Opacity + _fadePerSecond * dt, 0, 1);
        }

        public void Render(DrawingContext context, IBrush fill, CornerRadius radius)
        {
            var rect = Current;
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            // Corner radii of pills (9999) are limited to half the shorter side.
            var max = Math.Min(rect.Width, rect.Height) / 2;
            var limited = new CornerRadius(
                Math.Min(radius.TopLeft, max), Math.Min(radius.TopRight, max),
                Math.Min(radius.BottomRight, max), Math.Min(radius.BottomLeft, max));
            using (context.PushOpacity(Opacity))
            {
                context.DrawRectangle(fill, null, new RoundedRect(rect, limited));
            }
        }

        private static Rect Scale(Rect rect, double scale) => rect.CenterRect(new Rect(rect.Size * scale));

        private static void Trail(Edge start, Edge end, double movement)
        {
            if (Math.Abs(movement) >= 0.5)
            {
                (movement > 0 ? start : end).Spring = Springs.Bouncy;
            }
        }

        private void MoveTo(Rect rect, SpringCurve spring)
        {
            Target = rect;
            _left.Aim(rect.Left, spring);
            _top.Aim(rect.Top, spring);
            _right.Aim(rect.Right, spring);
            _bottom.Aim(rect.Bottom, spring);
        }
    }

    private sealed class Edge
    {
        private double _velocity;
        private double _target;

        public double X { get; private set; }

        public SpringCurve Spring { get; set; } = Springs.Snappy;

        public bool AtRest => Math.Abs(X - _target) < RestDistance && Math.Abs(_velocity) < RestVelocity;

        public void Reset(double value)
        {
            X = value;
            _target = value;
            _velocity = 0;
        }

        public void Aim(double target, SpringCurve spring)
        {
            _target = target;
            Spring = spring;
        }

        // Semi-implicit Euler on a unit mass: stable for these stiffnesses at 240 steps per second.
        public void Step(double dt)
        {
            var acceleration = -Spring.Stiffness * (X - _target) - Spring.Damping * _velocity;
            _velocity += acceleration * dt;
            X += _velocity * dt;
        }
    }
}
