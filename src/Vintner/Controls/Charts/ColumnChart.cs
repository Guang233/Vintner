using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Vintner.Animation;

namespace Vintner.Controls.Charts;

/// <param name="Label">Short axis label (may be skipped when crowded).</param>
/// <param name="Title">Tooltip header.</param>
/// <param name="Values">One value per series; the series order matches <see cref="ColumnChart.Series"/>.</param>
public sealed record ChartColumn(string Label, string Title, IReadOnlyList<double> Values);

/// <param name="IsOther">The folded remainder, drawn in neutral gray.</param>
public sealed record ChartSeries(string Name, int Slot, bool IsOther = false);

/// <summary>Stacked columns on one value axis, with a per-column tooltip listing every series.</summary>
public sealed class ColumnChart : ChartControl
{
    public static readonly StyledProperty<IReadOnlyList<ChartColumn>?> ColumnsProperty =
        AvaloniaProperty.Register<ColumnChart, IReadOnlyList<ChartColumn>?>(nameof(Columns));

    public static readonly StyledProperty<IReadOnlyList<ChartSeries>?> SeriesProperty =
        AvaloniaProperty.Register<ColumnChart, IReadOnlyList<ChartSeries>?>(nameof(Series));

    /// <summary>Axis ticks are multiples of this (e.g. 3600 for hours).</summary>
    public static readonly StyledProperty<double> TickUnitProperty =
        AvaloniaProperty.Register<ColumnChart, double>(nameof(TickUnit), 1);

    private const double MaxBarWidth = 24, Gap = 2, AxisGap = 8, LabelHeight = 20, TopPadding = 8;

    static ColumnChart() => AffectsRender<ColumnChart>(ColumnsProperty, SeriesProperty, TickUnitProperty);

    public IReadOnlyList<ChartColumn>? Columns
    {
        get => GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    public IReadOnlyList<ChartSeries>? Series
    {
        get => GetValue(SeriesProperty);
        set => SetValue(SeriesProperty, value);
    }

    public double TickUnit
    {
        get => GetValue(TickUnitProperty);
        set => SetValue(TickUnitProperty, value);
    }

    protected override TimeSpan GrowthDuration => Moves.ColumnsDuration;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ColumnsProperty)
        {
            Replay();
        }
    }

    public override void Render(DrawingContext context)
    {
        DrawHitArea(context);
        var columns = Columns;
        var series = Series ?? [];
        if (columns is not { Count: > 0 } || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var max = columns.Max(c => c.Values.Sum());
        var (step, top) = NiceScale(max, TickUnit);
        var ticks = Enumerable.Range(0, (int)Math.Round(top / step) + 1).Select(i => i * step).ToList();
        var tickTexts = ticks.Select(t => Text(FormatAxis(t), 11, MutedInk)).ToList();
        var left = tickTexts.Max(t => t.Width) + AxisGap;
        var plot = new Rect(left, TopPadding, Math.Max(1, Bounds.Width - left), Math.Max(1, Bounds.Height - TopPadding - LabelHeight));
        double Y(double value) => plot.Bottom - (value / top * plot.Height);

        // Recessive gridlines with tick labels; the baseline is a step stronger.
        for (var i = 0; i < ticks.Count; i++)
        {
            var y = Math.Round(Y(ticks[i])) + 0.5;
            context.DrawLine(i == 0 ? BaselinePen : GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            context.DrawText(tickTexts[i], new Point(left - AxisGap - tickTexts[i].Width, y - (tickTexts[i].Height / 2)));
        }

        var slot = plot.Width / columns.Count;
        var barWidth = Math.Max(2, Math.Min(MaxBarWidth, slot - Gap - Math.Min(slot * 0.35, 12)));
        var hovered = HoverPoint is { } p && plot.Inflate(new Thickness(0, TopPadding, 0, LabelHeight)).Contains(p)
            ? Math.Clamp((int)((p.X - plot.Left) / slot), 0, columns.Count - 1)
            : -1;
        if (hovered >= 0)
        {
            context.FillRectangle(HoverWash, new Rect(plot.Left + (hovered * slot), plot.Top, slot, plot.Height));
        }

        for (var i = 0; i < columns.Count; i++)
        {
            var x = plot.Left + (i * slot) + ((slot - barWidth) / 2);
            // Columns rise from the baseline one after another, left to right, with a little bounce.
            var grow = Moves.ColumnGrow.Ease(Phase(Growth, i, columns.Count, Moves.ColumnsSpread));
            var baseValue = 0.0;
            var topIndex = LastNonZero(columns[i].Values);
            for (var s = 0; s < columns[i].Values.Count; s++)
            {
                var value = columns[i].Values[s];
                if (value <= 0)
                {
                    continue;
                }

                var y0 = Y(baseValue * grow);
                var y1 = Y((baseValue + value) * grow);
                baseValue += value;

                // A 2px surface gap separates stacked segments.
                var bottom = s == FirstNonZero(columns[i].Values) ? y0 : y0 - Gap;
                if (bottom - y1 < 0.5)
                {
                    continue;
                }

                var color = ColorFor(series, s);
                context.DrawGeometry(new ImmutableSolidColorBrush(color), null, DataEndBar(new Rect(x, y1, barWidth, bottom - y1), roundTop: s == topIndex));
            }
        }

        DrawLabels(context, columns, plot, slot);

        if (hovered >= 0)
        {
            var column = columns[hovered];
            var rows = new List<TooltipRow>();
            for (var s = column.Values.Count - 1; s >= 0; s--)
            {
                if (column.Values[s] > 0)
                {
                    rows.Add(new TooltipRow(FormatValue(column.Values[s]), s < series.Count ? series[s].Name : null, ColorFor(series, s)));
                }
            }

            if (rows.Count == 0)
            {
                rows.Add(new TooltipRow(FormatValue(0)));
            }
            else if (rows.Count > 1)
            {
                rows.Insert(0, new TooltipRow(FormatValue(column.Values.Sum())));
            }

            DrawTooltip(context, new Point(plot.Left + ((hovered + 0.5) * slot), Y(column.Values.Sum())), column.Title, rows);
        }
    }

    private Color ColorFor(IReadOnlyList<ChartSeries> series, int index) =>
        index < series.Count && series[index].IsOther
            ? ChartPalette.Other(IsDark)
            : ChartPalette.Categorical(index < series.Count ? series[index].Slot : index, IsDark);

    /// <summary>Axis labels, skipping some when they would collide.</summary>
    private void DrawLabels(DrawingContext context, IReadOnlyList<ChartColumn> columns, Rect plot, double slot)
    {
        var labels = columns.Select(c => Text(c.Label, 11, MutedInk)).ToList();
        var widest = labels.Max(l => l.Width) + 8;
        var every = Math.Max(1, (int)Math.Ceiling(widest / slot));
        for (var i = 0; i < columns.Count; i += every)
        {
            var center = plot.Left + ((i + 0.5) * slot);
            var x = Math.Clamp(center - (labels[i].Width / 2), 0, Math.Max(0, Bounds.Width - labels[i].Width));
            context.DrawText(labels[i], new Point(x, plot.Bottom + 4));
        }
    }

    private static int FirstNonZero(IReadOnlyList<double> values)
    {
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] > 0)
            {
                return i;
            }
        }

        return -1;
    }

    private static int LastNonZero(IReadOnlyList<double> values)
    {
        for (var i = values.Count - 1; i >= 0; i--)
        {
            if (values[i] > 0)
            {
                return i;
            }
        }

        return -1;
    }
}
