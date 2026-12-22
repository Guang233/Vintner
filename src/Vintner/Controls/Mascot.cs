using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vintner.Animation;
using Vintner.Services;

namespace Vintner.Controls;

public enum MascotMood
{
    /// <summary>Looks at the user: greetings.</summary>
    Hello,

    /// <summary>Head tilted: nothing here yet, what shall we add?</summary>
    Curious,

    /// <summary>Looks to the side: searched, found nothing.</summary>
    Searching,

    /// <summary>Eyes closed with joy: done.</summary>
    Happy,

    /// <summary>Looks up, impatient: something is needed before it can start.</summary>
    Waiting,

    /// <summary>Only its eyes show above the ground: nothing here but itself.</summary>
    Peeking,

    /// <summary>Asleep: nothing has happened for a while.</summary>
    Sleepy,
}

/// <summary>
/// The drop of wine from Vintner's icon as a character, with a blush and an expression
/// (docs/06-ui-design.md §2, §6.2). For friendly moments only; never beside errors or crashes.
/// It performs when it appears and now and then after that, and laughs when clicked. In between
/// it stands still and asks for no frames, so a window left open costs nothing.
/// </summary>
public sealed class Mascot : Control
{
    private const double Ground = 224;
    private const double Height0 = 191;
    private const double Center = 128;

    /// <summary>Lets the page arrive first.</summary>
    private const double AppearDelay = 0.35;

    /// <summary>Two blinks, then the performance again.</summary>
    private const int RestsPerAct = 3;

    private static readonly TimeSpan Rest = TimeSpan.FromSeconds(3.2);
    private static readonly IBrush LightBody = new SolidColorBrush(Color.FromRgb(0x86, 0x29, 0x4F)).ToImmutable();
    private static readonly IBrush DarkBody = new SolidColorBrush(Color.FromRgb(0xB5, 0x47, 0x72)).ToImmutable();
    private static readonly IBrush Eyes = new SolidColorBrush(Color.FromRgb(0xFF, 0xF3, 0xEE)).ToImmutable();
    private static readonly IBrush Blush = new SolidColorBrush(Color.FromRgb(0xF0, 0x8C, 0xA4)).ToImmutable();
    private static readonly IPen Lid = new Pen(Eyes, 12, lineCap: PenLineCap.Round).ToImmutable();

    /// <summary>The start of <see cref="AppIcon.Body"/>, then three points for each curve.</summary>
    private static readonly Point[] Outline = ParseOutline(AppIcon.Body);

    public static readonly StyledProperty<MascotMood> MoodProperty = AvaloniaProperty.Register<Mascot, MascotMood>(nameof(Mood));

    private readonly DispatcherTimer _rest;
    private readonly List<Visual> _watched = [];
    private MascotPose _pose = MascotPose.Upright;
    private MascotPose _from;
    private MascotAct? _act;
    private double _time;
    private TimeSpan? _lastFrame;
    private bool _frameRequested;
    private int _rests;
    private int _pokes;
    private int _quickPokes;
    private long _lastPoke;

    public Mascot()
    {
        _rest = new DispatcherTimer { Interval = Rest };
        _rest.Tick += (_, _) => OnRested();
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public MascotMood Mood
    {
        get => GetValue(MoodProperty);
        set => SetValue(MoodProperty, value);
    }

    /// <summary>How it stands right now.</summary>
    internal MascotPose Pose
    {
        get => _pose;
        set => SetPose(value);
    }

    internal MascotAct? Act => _act;

    internal bool IsPerforming => _act is not null;

    private bool CanMove => IsEffectivelyVisible && TopLevel.GetTopLevel(this) is not null && !Motion.Reduced && !Choreo.IsInstant(this);

    /// <summary>The still pose of a mood, also what is shown with reduced motion.</summary>
    internal static MascotPose RestOf(MascotMood mood) => mood switch
    {
        MascotMood.Curious => new MascotPose(Turn: -12),
        MascotMood.Searching => new MascotPose(LookX: 18),
        MascotMood.Happy => new MascotPose(Smile: 1),
        MascotMood.Waiting => new MascotPose(LookY: -9),
        MascotMood.Peeking => new MascotPose(Hop: -46),
        MascotMood.Sleepy => new MascotPose(Sleep: 1),
        _ => MascotPose.Upright,
    };

    internal static MascotAct ActOf(MascotMood mood) => mood switch
    {
        MascotMood.Curious => MascotActs.Curious,
        MascotMood.Searching => MascotActs.Searching,
        MascotMood.Happy => MascotActs.Happy,
        MascotMood.Waiting => MascotActs.Waiting,
        MascotMood.Peeking => MascotActs.Peeking,
        MascotMood.Sleepy => MascotActs.Sleepy,
        _ => MascotActs.Hello,
    };

    public override void Render(DrawingContext context)
    {
        // Some room around the shape, enough for the tilt; jumps may leave the bounds.
        var scale = Math.Min(Bounds.Width, Bounds.Height) / 212;
        var pose = _pose;
        using (context.PushTransform(
            Matrix.CreateTranslation(-Center, -Center - pose.Hop)
            * Matrix.CreateRotation(pose.Turn * Math.PI / 180)
            * Matrix.CreateScale(scale, scale)
            * Matrix.CreateTranslation(Bounds.Width / 2, Bounds.Height / 2)))
        {
            var brush = ActualThemeVariant == ThemeVariant.Dark ? DarkBody : LightBody;
            using DrawingContext.PushedState? hidden = pose.Hop < 0 ? HideBelowGround(context, pose, brush) : null;
            var body = BodyOf(pose);
            context.DrawGeometry(brush, null, body);
            DrawSnore(context, pose, brush);
            DrawEye(context, pose, 97);
            DrawEye(context, pose, 159);

            // The cheeks turn with the face; the far one goes a little around the edge.
            using (context.PushGeometryClip(body))
            {
                context.DrawEllipse(Blush, null, Soft(pose, new Point(72 + pose.LookX, 182 + (pose.LookY / 2))), 13, 8);
                context.DrawEllipse(Blush, null, Soft(pose, new Point(184 + pose.LookX, 182 + (pose.LookY / 2))), 13, 8);
            }
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // Pages and wizard steps are hidden and shown again around it, which only they notice.
        _watched.AddRange(this.GetSelfAndVisualAncestors());
        foreach (var visual in _watched)
        {
            visual.PropertyChanged += OnVisibilityChanged;
        }

        Appear();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        foreach (var visual in _watched)
        {
            visual.PropertyChanged -= OnVisibilityChanged;
        }

        _watched.Clear();
        Stop();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnVisibilityChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty)
        {
            Appear();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MoodProperty)
        {
            Appear();
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (CanMove && _act != MascotActs.Dizzy && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            Play(NextReaction());
        }
    }

    private MascotAct NextReaction()
    {
        var now = Environment.TickCount64;
        _quickPokes = now - _lastPoke < 700 ? _quickPokes + 1 : 1;
        _lastPoke = now;
        if (_quickPokes >= 5)
        {
            return MascotActs.Dizzy;
        }

        return Mood switch
        {
            MascotMood.Peeking => MascotActs.Duck,
            MascotMood.Sleepy => MascotActs.Startled,
            _ => (_pokes++ % 3) switch
            {
                0 => MascotActs.Poked,
                1 => MascotActs.Somersault,
                _ => MascotActs.Startled,
            },
        };
    }

    private void Appear()
    {
        Stop();
        _rests = 0;
        if (CanMove)
        {
            Play(ActOf(Mood), AppearDelay);
        }
    }

    private void Stop()
    {
        _rest.Stop();
        _act = null;
        SetPose(RestOf(Mood));
    }

    private void Play(MascotAct act, double delay = 0)
    {
        _rest.Stop();
        _from = _pose;
        _act = act;
        _time = -delay;
        _lastFrame = null;
        RequestFrame();
    }

    private void OnRested()
    {
        if (!CanMove)
        {
            Stop();
            return;
        }

        // Nobody is looking at a window in the background.
        if (TopLevel.GetTopLevel(this) is Window { IsActive: false })
        {
            return;
        }

        _rests++;
        Play(_rests % RestsPerAct == 0 || Mood == MascotMood.Sleepy ? ActOf(Mood) : MascotActs.Blinks);
    }

    private void RequestFrame()
    {
        if (!_frameRequested && TopLevel.GetTopLevel(this) is { } top)
        {
            _frameRequested = true;
            top.RequestAnimationFrame(OnFrame);
        }
    }

    private void OnFrame(TimeSpan now)
    {
        _frameRequested = false;
        if (_act is not { } act)
        {
            return;
        }

        if (!CanMove)
        {
            Stop();
            return;
        }

        // The first frame only records the time; a stalled window goes on where it was.
        _time += Math.Min((now - (_lastFrame ?? now)).TotalSeconds, 0.05);
        _lastFrame = now;
        SetPose(act.PoseAt(_time, _from, RestOf(Mood)));
        if (_time < act.Seconds)
        {
            RequestFrame();
            return;
        }

        _act = null;
        _rest.Start();
    }

    private void SetPose(MascotPose pose)
    {
        if (_pose != pose)
        {
            _pose = pose;
            InvalidateVisual();
        }
    }

    /// <summary>A line of ground, and nothing of the body under it.</summary>
    private static DrawingContext.PushedState HideBelowGround(DrawingContext context, MascotPose pose, IBrush brush)
    {
        // The drawing is shifted by the hop; the ground is not.
        var ground = Ground + pose.Hop;
        using (context.PushOpacity(Math.Min(-pose.Hop / 30, 1) * 0.35))
        {
            context.DrawRectangle(brush, null, new RoundedRect(new Rect(Center - 104, ground, 208, 7), 3.5));
        }

        return context.PushClip(new Rect(-100, ground - 400, 456, 400));
    }

    private static void DrawSnore(DrawingContext context, MascotPose pose, IBrush brush)
    {
        // Three letters, one after the other, each larger and further away as it rises.
        for (var i = 0; i < 3 && pose.Snore > 0; i++)
        {
            var rise = (pose.Snore * 2) - (i * 0.5);
            if (rise is <= 0 or >= 1)
            {
                continue;
            }

            var size = 11 + (13 * rise);
            var corner = new Point(170 + (62 * rise) + (5 * Math.Sin(rise * Math.Tau)), 66 - (84 * rise));
            var letter = new StreamGeometry();
            using (var path = letter.Open())
            {
                path.BeginFigure(corner, isFilled: false);
                path.LineTo(corner + new Point(size, 0));
                path.LineTo(corner + new Point(0, size));
                path.LineTo(corner + new Point(size, size));
                path.EndFigure(isClosed: false);
            }

            using (context.PushOpacity(Math.Sin(rise * Math.PI)))
            {
                context.DrawGeometry(null, new Pen(brush, 6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), letter);
            }
        }
    }

    private static void DrawEye(DrawingContext context, MascotPose pose, double x)
    {
        var center = Soft(pose, new Point(x + pose.LookX, 153 + pose.LookY));
        if (pose.Smile > 0.5 || pose.Sleep > 0.5)
        {
            // Arched with joy, or hanging in sleep.
            var rise = pose.Smile > 0.5 ? 24 * ((pose.Smile * 2) - 1) : -16 * ((pose.Sleep * 2) - 1);
            var lid = new StreamGeometry();
            using (var path = lid.Open())
            {
                path.BeginFigure(center + new Point(-17, 7), isFilled: false);
                path.QuadraticBezierTo(center + new Point(0, 7 - rise), center + new Point(17, 7));
                path.EndFigure(isClosed: false);
            }

            context.DrawGeometry(null, Lid, lid);
            return;
        }

        var open = pose.Eyes * (1 - (Math.Max(pose.Smile, pose.Sleep) * 2));
        context.DrawEllipse(Eyes, null, center, 13 * Math.Max(1, open), Math.Max(20.5 * open, 3.5));
    }

    private static StreamGeometry BodyOf(MascotPose pose)
    {
        var body = new StreamGeometry();
        using var path = body.Open();
        path.BeginFigure(Soft(pose, Outline[0]), isFilled: true);
        for (var i = 1; i < Outline.Length; i += 3)
        {
            path.CubicBezierTo(Soft(pose, Outline[i]), Soft(pose, Outline[i + 1]), Soft(pose, Outline[i + 2]));
        }

        path.EndFigure(isClosed: true);
        return body;
    }

    /// <summary>Where a point of the body goes when it stretches and bends; the higher up, the further.</summary>
    private static Point Soft(MascotPose pose, Point point)
    {
        var height = Ground - point.Y;
        var share = height / Height0;
        return new Point(
            Center + ((point.X - Center) / Math.Sqrt(pose.Stretch)) + (pose.Bend * share * share),
            Ground - (height * pose.Stretch));
    }

    private static Point[] ParseOutline(string path)
    {
        var numbers = path.Split(['M', 'C', 'Z', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(n => double.Parse(n, CultureInfo.InvariantCulture))
            .ToArray();
        return [.. numbers.Chunk(2).Select(p => new Point(p[0], p[1]))];
    }
}
