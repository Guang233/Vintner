using System.Globalization;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Vintner.Animation;

namespace Vintner.Controls.Charts;

/// <param name="Slot">Categorical palette slot.</param>
public sealed record ChartPart(string Name, double Value, int Slot);

/// <summary>
/// One whole split into parts (a tall segmented bar): 28px, 4px corners, the share printed inside
/// when it fits. A legend next to it names the parts.
/// </summary>
public sealed class SegmentedBar : ChartControl
{
    public static readonly StyledProperty<IReadOnlyList<ChartPart>?> PartsProperty =
        AvaloniaProperty.Register<SegmentedBar, IReadOnlyList<ChartPart>?>(nameof(Parts));

    private const double BarHeight = 28, Gap = 2;

    static SegmentedBar() => AffectsRender<SegmentedBar>(PartsProperty);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PartsProperty)
        {
            Replay();
        }
    }

    public IReadOnlyList<ChartPart>? Parts
    {
        get => GetValue(PartsProperty);
        set => SetValue(PartsProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, BarHeight);

    public override void Render(DrawingContext context)
    {
        DrawHitArea(context);
        var parts = Parts?.Where(p => p.Value > 0).ToList();
        if (parts is not { Count: > 0 })
        {
            return;
        }

        // The bar is uncovered from the left, so the shares appear in order.
        using var wipe = context.PushClip(new Rect(0, 0, Bounds.Width * Moves.ShareGrow.Ease(Growth), Bounds.Height));
        var total = parts.Sum(p => p.Value);
        var available = Bounds.Width - (Gap * (parts.Count - 1));
        var x = 0.0;
        var hovered = -1;
        var rects = new List<Rect>();
        for (var i = 0; i < parts.Count; i++)
        {
            var width = Math.Max(1, parts[i].Value / total * available);
            var rect = new Rect(x, 0, width, BarHeight);
            rects.Add(rect);
            context.DrawRectangle(new ImmutableSolidColorBrush(ChartPalette.Categorical(parts[i].Slot, IsDark)), null, rect, 4, 4);

            var share = Text((parts[i].Value / total).ToString("P0", CultureInfo.CurrentCulture), 12, new ImmutableSolidColorBrush(ChartPalette.TextOn(parts[i].Slot, IsDark)), FontWeight.SemiBold);
            if (share.Width + 16 <= width)
            {
                context.DrawText(share, new Point(rect.Left + 8, (BarHeight - share.Height) / 2));
            }

            if (HoverPoint is { } p && rect.Inflate(new Thickness(Gap / 2, 0)).Contains(p))
            {
                hovered = i;
            }

            x += width + Gap;
        }

        if (hovered >= 0)
        {
            var part = parts[hovered];
            DrawTooltip(context, new Point(rects[hovered].Center.X, BarHeight / 2), part.Name,
                [new TooltipRow(FormatValue(part.Value), (part.Value / total).ToString("P0", CultureInfo.CurrentCulture), ChartPalette.Categorical(part.Slot, IsDark))]);
        }
    }
}

/// <summary>A single horizontal bar for ranked lists, in the accent: a capsule as tall as the control.</summary>
public sealed class ShareBar : ChartControl
{
    public static readonly StyledProperty<double> FractionProperty = AvaloniaProperty.Register<ShareBar, double>(nameof(Fraction));

    static ShareBar() => AffectsRender<ShareBar>(FractionProperty);

    protected override TimeSpan GrowthDuration => Moves.ShareDuration;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FractionProperty)
        {
            Replay();
        }
    }

    /// <summary>0 to 1 of the available width.</summary>
    public double Fraction
    {
        get => GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, 10);

    public override void Render(DrawingContext context)
    {
        DrawHitArea(context);
        // The capsule extends from the left and settles at its length.
        var width = Math.Clamp(Fraction, 0, 1) * Bounds.Width * Moves.ShareGrow.Ease(Growth);
        if (width < 1)
        {
            return;
        }

        context.DrawGeometry(Accent, null, DataEndBar(new Rect(0, 0, Math.Max(width, Bounds.Height), Bounds.Height), roundTop: false, roundRight: true, radius: Bounds.Height / 2));
    }
}

/// <param name="X">Position on the horizontal axis (e.g. a day number).</param>
/// <param name="Title">Tooltip header and axis label.</param>
public sealed record LinePoint(double X, double Y, string Title);

/// <summary>One series as a 2px line with a light area wash, an end marker and label, and a crosshair tooltip.</summary>
public sealed class LineChart : ChartControl
{
    public static readonly StyledProperty<IReadOnlyList<LinePoint>?> PointsProperty =
        AvaloniaProperty.Register<LineChart, IReadOnlyList<LinePoint>?>(nameof(Points));

    public static readonly StyledProperty<double> TickUnitProperty = AvaloniaProperty.Register<LineChart, double>(nameof(TickUnit), 1);

    private const double AxisGap = 8, LabelHeight = 20, TopPadding = 10, EndLabelRoom = 8;

    static LineChart() => AffectsRender<LineChart>(PointsProperty, TickUnitProperty);

    private static readonly CubicEaseInOut LineDraw = new();

    protected override TimeSpan GrowthDuration => Moves.LineDuration;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PointsProperty)
        {
            Replay();
        }
    }

    public IReadOnlyList<LinePoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public double TickUnit
    {
        get => GetValue(TickUnitProperty);
        set => SetValue(TickUnitProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        DrawHitArea(context);
        var points = Points;
        if (points is not { Count: > 0 } || Bounds.Width <= 0)
        {
            return;
        }

        var (step, top) = NiceScale(points.Max(p => p.Y), TickUnit);
        var ticks = Enumerable.Range(0, (int)Math.Round(top / step) + 1).Select(i => i * step).ToList();
        var tickTexts = ticks.Select(t => Text(FormatAxis(t), 11, MutedInk)).ToList();
        var left = tickTexts.Max(t => t.Width) + AxisGap;
        var plot = new Rect(left + 6, TopPadding, Math.Max(1, Bounds.Width - left - 6 - EndLabelRoom), Math.Max(1, Bounds.Height - TopPadding - LabelHeight));
        var minX = points[0].X;
        var spanX = Math.Max(1, points[^1].X - minX);
        Point At(LinePoint p) => new(points.Count == 1 ? plot.Right : plot.Left + ((p.X - minX) / spanX * plot.Width), plot.Bottom - (p.Y / top * plot.Height));

        for (var i = 0; i < ticks.Count; i++)
        {
            var y = Math.Round(plot.Bottom - (ticks[i] / top * plot.Height)) + 0.5;
            context.DrawLine(i == 0 ? BaselinePen : GridPen, new Point(plot.Left - 6, y), new Point(plot.Right, y));
            context.DrawText(tickTexts[i], new Point(left - AxisGap - tickTexts[i].Width, y - (tickTexts[i].Height / 2)));
        }

        var color = AccentColor;
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var l = line.Open())
        using (var a = area.Open())
        {
            var first = At(points[0]);
            l.BeginFigure(first, false);
            a.BeginFigure(new Point(first.X, plot.Bottom), true);
            a.LineTo(first);
            foreach (var p in points.Skip(1))
            {
                l.LineTo(At(p));
                a.LineTo(At(p));
            }

            a.LineTo(new Point(At(points[^1]).X, plot.Bottom));
            l.EndFigure(false);
            a.EndFigure(true);
        }

        // The line draws itself from the left; the end marker pops once the pen arrives.
        var drawn = LineDraw.Ease(Growth);
        using (context.PushClip(new Rect(0, 0, plot.Left + (plot.Width * drawn) + 4, Bounds.Height)))
        {
            context.DrawGeometry(new ImmutableSolidColorBrush(color, 0.10), null, area);
            context.DrawGeometry(null, new Pen(new ImmutableSolidColorBrush(color), 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);
        }

        // End marker with a 2px surface ring, and the end value as the one direct label.
        var end = At(points[^1]);
        var arrived = Moves.MarkerPop.Ease(Math.Clamp((Growth - 0.7) / 0.3, 0, 1));
        if (arrived > 0)
        {
            context.DrawEllipse(new ImmutableSolidColorBrush(color), new Pen(Surface, 2), end, 5 * arrived, 5 * arrived);
            using (context.PushOpacity(Math.Clamp(arrived, 0, 1)))
            {
                var endText = Text(FormatValue(points[^1].Y), 12, Ink, FontWeight.SemiBold);
                context.DrawText(endText, new Point(Math.Max(plot.Left, end.X - endText.Width - 8), Math.Max(0, end.Y - endText.Height - 6)));
            }
        }

        var firstLabel = Text(points[0].Title, 11, MutedInk);
        var lastLabel = Text(points[^1].Title, 11, MutedInk);
        context.DrawText(firstLabel, new Point(plot.Left, plot.Bottom + 4));
        if (points.Count > 1 && plot.Left + firstLabel.Width + 16 < plot.Right - lastLabel.Width)
        {
            context.DrawText(lastLabel, new Point(plot.Right - lastLabel.Width, plot.Bottom + 4));
        }

        // The crosshair snaps to the nearest point.
        if (HoverPoint is { } pointer && pointer.X >= plot.Left - 6 && pointer.X <= plot.Right + EndLabelRoom)
        {
            var nearest = points.MinBy(p => Math.Abs(At(p).X - pointer.X))!;
            var at = At(nearest);
            context.DrawLine(BaselinePen, new Point(Math.Round(at.X) + 0.5, plot.Top), new Point(Math.Round(at.X) + 0.5, plot.Bottom));
            context.DrawEllipse(new ImmutableSolidColorBrush(color), new Pen(Surface, 2), at, 5, 5);
            DrawTooltip(context, at, nearest.Title, [new TooltipRow(FormatValue(nearest.Y))]);
        }
    }
}
