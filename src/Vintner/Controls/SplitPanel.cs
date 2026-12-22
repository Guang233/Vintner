using Avalonia;
using Avalonia.Controls;

namespace Vintner.Controls;

/// <summary>
/// Two columns of content (a main one and a side one) that stack once the panel is narrower than
/// <see cref="StackBelow"/>: side by side, both are as tall as the taller one (islands line up);
/// stacked, the side content follows the main content at full width. Children marked
/// <c>SplitPanel.IsSide="True"</c> go in the side column, the rest in the main one (several
/// children in one column share it, as in a single grid cell; usually only one is visible).
/// A column without visible children leaves its width to the other.
/// The side column is <see cref="SideWidth"/> wide, or, when that is not set,
/// <see cref="SideShare"/> of the width.
/// </summary>
public sealed class SplitPanel : Panel
{
    public static readonly AttachedProperty<bool> IsSideProperty =
        AvaloniaProperty.RegisterAttached<SplitPanel, Control, bool>("IsSide");

    public static readonly StyledProperty<double> SideWidthProperty =
        AvaloniaProperty.Register<SplitPanel, double>(nameof(SideWidth), double.NaN);

    public static readonly StyledProperty<double> SideShareProperty =
        AvaloniaProperty.Register<SplitPanel, double>(nameof(SideShare), 0.4);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<SplitPanel, double>(nameof(Spacing), 16);

    public static readonly StyledProperty<double> StackSpacingProperty =
        AvaloniaProperty.Register<SplitPanel, double>(nameof(StackSpacing), 16);

    public static readonly StyledProperty<double> StackBelowProperty =
        AvaloniaProperty.Register<SplitPanel, double>(nameof(StackBelow), 880);

    static SplitPanel()
    {
        AffectsMeasure<SplitPanel>(SideWidthProperty, SideShareProperty, SpacingProperty, StackSpacingProperty, StackBelowProperty);
        AffectsParentMeasure<SplitPanel>(IsSideProperty);
    }

    public static bool GetIsSide(Control control) => control.GetValue(IsSideProperty);

    public static void SetIsSide(Control control, bool value) => control.SetValue(IsSideProperty, value);

    public double SideWidth
    {
        get => GetValue(SideWidthProperty);
        set => SetValue(SideWidthProperty, value);
    }

    public double SideShare
    {
        get => GetValue(SideShareProperty);
        set => SetValue(SideShareProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public double StackSpacing
    {
        get => GetValue(StackSpacingProperty);
        set => SetValue(StackSpacingProperty, value);
    }

    public double StackBelow
    {
        get => GetValue(StackBelowProperty);
        set => SetValue(StackBelowProperty, value);
    }

    /// <summary>Whether the columns are stacked at the panel's last measured width.</summary>
    public bool IsStacked { get; private set; }

    private double _mainHeight, _sideHeight;

    private (double Main, double Side) Widths(double width)
    {
        if (!Column(side: false).Any() || !Column(side: true).Any())
        {
            return (width, width);
        }

        var side = double.IsNaN(SideWidth) ? (width - Spacing) * SideShare : SideWidth;
        return (Math.Max(0, width - Spacing - side), side);
    }

    private IEnumerable<Control> Column(bool side) => Children.Where(c => c.IsVisible && GetIsSide(c) == side);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = availableSize.Width;
        IsStacked = width < StackBelow;
        var (main, side) = IsStacked ? (width, width) : Widths(width);
        _mainHeight = Measure(Column(side: false), main);
        _sideHeight = Measure(Column(side: true), side);
        var height = IsStacked
            ? _mainHeight + _sideHeight + (_mainHeight > 0 && _sideHeight > 0 ? StackSpacing : 0)
            : Math.Max(_mainHeight, _sideHeight);
        return new Size(double.IsInfinity(width) ? 0 : width, height);

        static double Measure(IEnumerable<Control> column, double width)
        {
            var height = 0.0;
            foreach (var child in column)
            {
                child.Measure(new Size(width, double.PositiveInfinity));
                height = Math.Max(height, child.DesiredSize.Height);
            }

            return height;
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (IsStacked)
        {
            Place(Column(side: false), new Rect(0, 0, finalSize.Width, _mainHeight));
            var top = _mainHeight > 0 ? _mainHeight + StackSpacing : 0;
            Place(Column(side: true), new Rect(0, top, finalSize.Width, _sideHeight));
        }
        else
        {
            var (main, side) = Widths(finalSize.Width);
            Place(Column(side: false), new Rect(0, 0, main, finalSize.Height));
            Place(Column(side: true), new Rect(finalSize.Width - side, 0, side, finalSize.Height));
        }

        return finalSize;

        static void Place(IEnumerable<Control> column, Rect rect)
        {
            foreach (var child in column)
            {
                child.Arrange(rect);
            }
        }
    }
}
