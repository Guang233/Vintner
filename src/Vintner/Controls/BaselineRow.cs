using Avalonia;
using Avalonia.Controls;

namespace Vintner.Controls;

/// <summary>
/// Texts side by side on one baseline. Fonts differ in how much room they leave above it, so
/// digits (Inter) next to CJK (a fallback font) sit too high when only their tops line up. Runs of
/// one text share a baseline too, but a bold run after a regular one keeps the regular CJK font.
/// </summary>
public sealed class BaselineRow : Panel
{
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<BaselineRow, double>(nameof(Spacing), 6);

    static BaselineRow() => AffectsMeasure<BaselineRow>(SpacingProperty);

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    private IEnumerable<Control> Shown => Children.Where(c => c.IsVisible);

    /// <summary>Distance from the top of a child to the line its text stands on.</summary>
    internal static double BaselineOf(Control child) =>
        child is TextBlock text ? text.Margin.Top + text.Padding.Top + text.TextLayout.Baseline : child.DesiredSize.Height;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0, above = 0, below = 0;
        foreach (var child in Shown)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            var baseline = BaselineOf(child);
            above = Math.Max(above, baseline);
            below = Math.Max(below, child.DesiredSize.Height - baseline);
            width += (width > 0 ? Spacing : 0) + child.DesiredSize.Width;
        }

        return new Size(width, above + below);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var shown = Shown.ToList();
        var above = shown.Select(BaselineOf).DefaultIfEmpty().Max();
        var x = 0.0;
        foreach (var child in shown)
        {
            child.Arrange(new Rect(x, above - BaselineOf(child), child.DesiredSize.Width, child.DesiredSize.Height));
            x += child.DesiredSize.Width + Spacing;
        }

        return finalSize;
    }
}
