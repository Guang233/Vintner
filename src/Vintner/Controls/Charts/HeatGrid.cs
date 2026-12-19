using Avalonia;
using Avalonia.Media;
using Vintner.Animation;

namespace Vintner.Controls.Charts;

/// <param name="Value">Null when the cell does not exist (e.g. a future day).</param>
/// <param name="Title">Tooltip header, e.g. the date.</param>
public sealed record HeatCell(double? Value, string Title);

/// <summary>
/// A grid of cells colored by magnitude on one sequential hue (e.g. a year calendar or
/// weekday × hour). Cells are filled column by column: index = column * rows + row.
/// </summary>
public sealed class HeatGrid : ChartControl
{
    public static readonly StyledProperty<IReadOnlyList<HeatCell>?> CellsProperty =
        AvaloniaProperty.Register<HeatGrid, IReadOnlyList<HeatCell>?>(nameof(Cells));

    public static readonly StyledProperty<int> RowsProperty = AvaloniaProperty.Register<HeatGrid, int>(nameof(Rows), 7);

    /// <summary>Labels beside rows; null entries are skipped.</summary>
    public static readonly StyledProperty<IReadOnlyList<string?>?> RowLabelsProperty =
        AvaloniaProperty.Register<HeatGrid, IReadOnlyList<string?>?>(nameof(RowLabels));

    /// <summary>Labels above columns, keyed by column index.</summary>
    public static readonly StyledProperty<IReadOnlyDictionary<int, string>?> ColumnLabelsProperty =
        AvaloniaProperty.Register<HeatGrid, IReadOnlyDictionary<int, string>?>(nameof(ColumnLabels));

    public static readonly StyledProperty<string?> LessTextProperty = AvaloniaProperty.Register<HeatGrid, string?>(nameof(LessText));

    public static readonly StyledProperty<string?> MoreTextProperty = AvaloniaProperty.Register<HeatGrid, string?>(nameof(MoreText));

    public static readonly StyledProperty<double> MaxCellSizeProperty = AvaloniaProperty.Register<HeatGrid, double>(nameof(MaxCellSize), 16);

    private const double Gap = 2, LabelGap = 6, LegendHeight = 22;

    static HeatGrid()
    {
        AffectsRender<HeatGrid>(CellsProperty, RowsProperty, RowLabelsProperty, ColumnLabelsProperty, LessTextProperty, MoreTextProperty);
        AffectsMeasure<HeatGrid>(CellsProperty, RowsProperty, RowLabelsProperty, ColumnLabelsProperty, MaxCellSizeProperty);
    }

    protected override TimeSpan GrowthDuration => Moves.HeatDuration;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CellsProperty)
        {
            Replay();
        }
    }

    public IReadOnlyList<HeatCell>? Cells
    {
        get => GetValue(CellsProperty);
        set => SetValue(CellsProperty, value);
    }

    public int Rows
    {
        get => GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    public IReadOnlyList<string?>? RowLabels
    {
        get => GetValue(RowLabelsProperty);
        set => SetValue(RowLabelsProperty, value);
    }

    public IReadOnlyDictionary<int, string>? ColumnLabels
    {
        get => GetValue(ColumnLabelsProperty);
        set => SetValue(ColumnLabelsProperty, value);
    }

    public string? LessText
    {
        get => GetValue(LessTextProperty);
        set => SetValue(LessTextProperty, value);
    }

    public string? MoreText
    {
        get => GetValue(MoreTextProperty);
        set => SetValue(MoreTextProperty, value);
    }

    public double MaxCellSize
    {
        get => GetValue(MaxCellSizeProperty);
        set => SetValue(MaxCellSizeProperty, value);
    }

    private int ColumnCount => Cells is { Count: > 0 } cells ? (cells.Count + Rows - 1) / Rows : 0;

    private double LeftWidth => RowLabels is { Count: > 0 } labels
        ? labels.Where(l => l is not null).Select(l => Text(l!, 11, MutedInk).Width).DefaultIfEmpty().Max() + LabelGap
        : 0;

    private double TopHeight => ColumnLabels is { Count: > 0 } ? 18 : 0;

    private double CellSize(double width) =>
        ColumnCount == 0 ? 0 : Math.Clamp(((width - LeftWidth) / ColumnCount) - Gap, 4, MaxCellSize);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? (ColumnCount * (MaxCellSize + Gap)) + LeftWidth : availableSize.Width;
        var cell = CellSize(width);
        return new Size(Math.Min(width, LeftWidth + (ColumnCount * (cell + Gap))), TopHeight + (Rows * (cell + Gap)) + LegendHeight);
    }

    public override void Render(DrawingContext context)
    {
        DrawHitArea(context);
        var cells = Cells;
        if (cells is not { Count: > 0 } || Rows <= 0)
        {
            return;
        }

        var left = LeftWidth;
        var top = TopHeight;
        var cell = CellSize(Bounds.Width);
        var pitch = cell + Gap;
        var max = cells.Max(c => c.Value ?? 0);

        if (RowLabels is { } rowLabels)
        {
            for (var r = 0; r < Math.Min(Rows, rowLabels.Count); r++)
            {
                if (rowLabels[r] is { } label)
                {
                    var text = Text(label, 11, MutedInk);
                    context.DrawText(text, new Point(left - LabelGap - text.Width, top + (r * pitch) + ((cell - text.Height) / 2)));
                }
            }
        }

        if (ColumnLabels is { } columnLabels)
        {
            foreach (var (column, label) in columnLabels)
            {
                context.DrawText(Text(label, 11, MutedInk), new Point(left + (column * pitch), 0));
            }
        }

        var hovered = -1;
        var columns = (cells.Count + Rows - 1) / Rows;
        for (var i = 0; i < cells.Count; i++)
        {
            if (cells[i].Value is not { } value)
            {
                continue;
            }

            var rect = new Rect(left + (i / Rows * pitch), top + (i % Rows * pitch), cell, cell);
            // Cells ripple in column by column (week by week, hour by hour), each popping from 40 %.
            var local = Phase(Growth, i / Rows, columns, Moves.HeatSpread);
            var size = cell * (0.4 + (0.6 * Moves.HeatCellPop.Ease(local)));
            var shown = new Rect(rect.Center.X - (size / 2), rect.Center.Y - (size / 2), size, size);
            context.DrawRectangle(new SolidColorBrush(ColorFor(value, max), Math.Clamp(local * 2.5, 0, 1)), null, shown, 2, 2);
            if (HoverPoint is { } p && rect.Inflate(Gap / 2).Contains(p))
            {
                hovered = i;
            }
        }

        DrawLegend(context, top + (Rows * pitch), cell);

        if (hovered >= 0)
        {
            var rect = new Rect(left + (hovered / Rows * pitch), top + (hovered % Rows * pitch), cell, cell);
            context.DrawRectangle(null, new Pen(Ink, 1.5), rect.Inflate(1), 3, 3);
            DrawTooltip(context, new Point(rect.Right, rect.Center.Y), cells[hovered].Title, [new TooltipRow(FormatValue(cells[hovered].Value ?? 0))]);
        }
    }

    private Color ColorFor(double value, double max)
    {
        if (value <= 0 || max <= 0)
        {
            return ChartPalette.Empty(IsDark);
        }

        var step = (int)Math.Ceiling(value / max * ChartPalette.SequentialSteps);
        return ChartPalette.Sequential(step, IsDark);
    }

    /// <summary>"Less ■■■■■ More" at the bottom right.</summary>
    private void DrawLegend(DrawingContext context, double y, double cell)
    {
        if (LessText is null || MoreText is null)
        {
            return;
        }

        var size = Math.Min(cell, 12);
        var less = Text(LessText, 11, MutedInk);
        var more = Text(MoreText, 11, MutedInk);
        var width = less.Width + 6 + ((ChartPalette.SequentialSteps + 1) * (size + Gap)) + 4 + more.Width;
        var right = Math.Min(Bounds.Width, LeftWidth + (ColumnCount * (cell + Gap)));
        var x = Math.Max(0, right - width);
        var middle = y + 6 + (size / 2);
        context.DrawText(less, new Point(x, middle - (less.Height / 2)));
        x += less.Width + 6;
        for (var step = 0; step <= ChartPalette.SequentialSteps; step++)
        {
            var color = step == 0 ? ChartPalette.Empty(IsDark) : ChartPalette.Sequential(step, IsDark);
            context.DrawRectangle(new SolidColorBrush(color), null, new Rect(x, middle - (size / 2), size, size), 2, 2);
            x += size + Gap;
        }

        context.DrawText(more, new Point(x + 4, middle - (more.Height / 2)));
    }
}
