using Avalonia;
using Avalonia.Controls;

namespace Vintner.Controls;

/// <summary>
/// Items panel of the sidebar: stacks the items from the top and keeps the last
/// <see cref="BottomCount"/> items (settings) at the bottom, so one list, and one selection,
/// covers both groups (Figma "Sidebar island").
/// </summary>
public sealed class SidebarPanel : Panel, IItemGroups
{
    public static readonly StyledProperty<int> BottomCountProperty =
        AvaloniaProperty.Register<SidebarPanel, int>(nameof(BottomCount), 1);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<SidebarPanel, double>(nameof(Spacing), 2);

    static SidebarPanel()
    {
        AffectsMeasure<SidebarPanel>(BottomCountProperty, SpacingProperty);
    }

    public int BottomCount
    {
        get => GetValue(BottomCountProperty);
        set => SetValue(BottomCountProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    private int BottomStart => Math.Max(0, Children.Count - BottomCount);

    public bool InSameGroup(int firstIndex, int secondIndex) => (firstIndex < BottomStart) == (secondIndex < BottomStart);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = 0.0;
        var height = 0.0;
        var visible = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            if (!child.IsVisible)
            {
                continue;
            }

            width = Math.Max(width, child.DesiredSize.Width);
            height += child.DesiredSize.Height;
            visible++;
        }

        height += Math.Max(0, visible - 1) * Spacing;
        return new Size(width, double.IsInfinity(availableSize.Height) ? height : Math.Max(height, availableSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var bottomStart = BottomStart;

        var y = 0.0;
        for (var i = 0; i < bottomStart; i++)
        {
            y = Place(Children[i], y, finalSize.Width);
        }

        var bottomHeight = 0.0;
        for (var i = bottomStart; i < Children.Count; i++)
        {
            if (Children[i].IsVisible)
            {
                bottomHeight += Children[i].DesiredSize.Height + Spacing;
            }
        }

        y = Math.Max(y, finalSize.Height - Math.Max(0, bottomHeight - Spacing));
        for (var i = bottomStart; i < Children.Count; i++)
        {
            y = Place(Children[i], y, finalSize.Width);
        }

        return finalSize;
    }

    private double Place(Control child, double y, double width)
    {
        if (!child.IsVisible)
        {
            return y;
        }

        child.Arrange(new Rect(0, y, width, child.DesiredSize.Height));
        return y + child.DesiredSize.Height + Spacing;
    }
}
