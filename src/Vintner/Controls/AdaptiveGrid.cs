using Avalonia;
using Avalonia.Controls;

namespace Vintner.Controls;

/// <summary>
/// Equal columns that fold as the panel narrows: as many columns as fit at
/// <see cref="MinItemWidth"/> each, up to <see cref="MaxColumns"/>, but only counts that split
/// the children into full rows (four tiles go 4, 2, 1; never 3 and a lone one). Every item in a
/// row gets the row's height, so islands side by side line up.
/// </summary>
public sealed class AdaptiveGrid : Panel
{
    public static readonly StyledProperty<double> MinItemWidthProperty =
        AvaloniaProperty.Register<AdaptiveGrid, double>(nameof(MinItemWidth), 200);

    public static readonly StyledProperty<int> MaxColumnsProperty =
        AvaloniaProperty.Register<AdaptiveGrid, int>(nameof(MaxColumns), int.MaxValue);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<AdaptiveGrid, double>(nameof(Spacing), 16);

    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<AdaptiveGrid, double>(nameof(RowSpacing), double.NaN);

    static AdaptiveGrid()
    {
        AffectsMeasure<AdaptiveGrid>(MinItemWidthProperty, MaxColumnsProperty, SpacingProperty, RowSpacingProperty);
    }

    public double MinItemWidth
    {
        get => GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    public int MaxColumns
    {
        get => GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>Between rows; the same as <see cref="Spacing"/> unless set.</summary>
    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    private double RowGap => double.IsNaN(RowSpacing) ? Spacing : RowSpacing;

    /// <summary>How many columns <paramref name="count"/> items get in <paramref name="width"/>.</summary>
    internal static int ColumnsFor(int count, double width, double minItemWidth, double spacing, int maxColumns)
    {
        for (var n = Math.Min(count, maxColumns); n > 1; n--)
        {
            if (count % n == 0 && (width - ((n - 1) * spacing)) / n >= minItemWidth)
            {
                return n;
            }
        }

        return 1;
    }

    private List<Control> Shown => [.. Children.Where(c => c.IsVisible)];

    private double[] _rowHeights = [];

    protected override Size MeasureOverride(Size availableSize)
    {
        var shown = Shown;
        if (shown.Count == 0)
        {
            return default;
        }

        var width = double.IsInfinity(availableSize.Width) ? shown.Count * MinItemWidth : availableSize.Width;
        var columns = ColumnsFor(shown.Count, width, MinItemWidth, Spacing, MaxColumns);
        var itemWidth = Math.Max(0, (width - ((columns - 1) * Spacing)) / columns);
        var rows = (shown.Count + columns - 1) / columns;
        _rowHeights = new double[rows];
        for (var i = 0; i < shown.Count; i++)
        {
            shown[i].Measure(new Size(itemWidth, double.PositiveInfinity));
            _rowHeights[i / columns] = Math.Max(_rowHeights[i / columns], shown[i].DesiredSize.Height);
        }

        return new Size(width, _rowHeights.Sum() + ((rows - 1) * RowGap));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var shown = Shown;
        if (shown.Count == 0)
        {
            return finalSize;
        }

        var columns = ColumnsFor(shown.Count, finalSize.Width, MinItemWidth, Spacing, MaxColumns);
        var itemWidth = Math.Max(0, (finalSize.Width - ((columns - 1) * Spacing)) / columns);
        var y = 0.0;
        for (var i = 0; i < shown.Count; i++)
        {
            var row = i / columns;
            if (row >= _rowHeights.Length)
            {
                break;
            }

            if (i > 0 && i % columns == 0)
            {
                y += _rowHeights[row - 1] + RowGap;
            }

            shown[i].Arrange(new Rect((i % columns) * (itemWidth + Spacing), y, itemWidth, _rowHeights[row]));
        }

        return finalSize;
    }
}
