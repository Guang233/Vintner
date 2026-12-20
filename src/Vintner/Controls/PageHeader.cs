using Avalonia;
using Avalonia.Controls;

namespace Vintner.Controls;

/// <summary>
/// A page's header line: the title on the left, the page's toolbar on the right, and room on
/// the right for the window controls floating there (<see cref="ControlsWidth"/>). When the
/// title and the toolbar no longer fit side by side, the toolbar moves to a line of its own
/// under the title (left-aligned with it) instead of being squeezed over the title and cut off.
/// The first child is the title, the second (if any) the toolbar. Each line is at least
/// <see cref="LineHeight"/> tall, and things on it are centred on it.
/// </summary>
public sealed class PageHeader : Panel
{
    public static readonly StyledProperty<double> LineHeightProperty =
        AvaloniaProperty.Register<PageHeader, double>(nameof(LineHeight), 58);

    public static readonly StyledProperty<double> ControlsWidthProperty =
        AvaloniaProperty.Register<PageHeader, double>(nameof(ControlsWidth), 172);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<PageHeader, double>(nameof(Spacing), 16);

    public static readonly StyledProperty<double> LineSpacingProperty =
        AvaloniaProperty.Register<PageHeader, double>(nameof(LineSpacing), 8);

    static PageHeader()
    {
        AffectsMeasure<PageHeader>(LineHeightProperty, ControlsWidthProperty, SpacingProperty, LineSpacingProperty);
    }

    public double LineHeight
    {
        get => GetValue(LineHeightProperty);
        set => SetValue(LineHeightProperty, value);
    }

    public double ControlsWidth
    {
        get => GetValue(ControlsWidthProperty);
        set => SetValue(ControlsWidthProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public double LineSpacing
    {
        get => GetValue(LineSpacingProperty);
        set => SetValue(LineSpacingProperty, value);
    }

    /// <summary>Whether the toolbar sits on its own line under the title.</summary>
    public bool IsWrapped { get; private set; }

    private Control? Title => Children.Count > 0 && Children[0].IsVisible ? Children[0] : null;

    private Control? Tools => Children.Count > 1 && Children[1].IsVisible ? Children[1] : null;

    private double FirstLine => Math.Max(LineHeight, Math.Max(Title?.DesiredSize.Height ?? 0, IsWrapped ? 0 : Tools?.DesiredSize.Height ?? 0));

    protected override Size MeasureOverride(Size availableSize)
    {
        var infinite = new Size(double.PositiveInfinity, double.PositiveInfinity);
        Title?.Measure(infinite);
        Tools?.Measure(infinite);
        var title = Title?.DesiredSize.Width ?? 0;
        var tools = Tools?.DesiredSize.Width ?? 0;
        IsWrapped = Tools is not null && title + Spacing + tools + ControlsWidth > availableSize.Width;
        if (IsWrapped)
        {
            // On its own line the toolbar may use the whole width, still never more.
            Tools!.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        }

        var height = FirstLine + (IsWrapped ? LineSpacing + Math.Max(LineHeight, Tools!.DesiredSize.Height) : 0);
        return new Size(double.IsInfinity(availableSize.Width) ? title + Spacing + tools + ControlsWidth : availableSize.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var first = FirstLine;
        if (Title is { } title)
        {
            var width = Math.Min(title.DesiredSize.Width, Math.Max(0, finalSize.Width - ControlsWidth));
            title.Arrange(new Rect(0, (first - title.DesiredSize.Height) / 2, width, title.DesiredSize.Height));
        }

        if (Tools is { } tools)
        {
            var size = tools.DesiredSize;
            if (IsWrapped)
            {
                var line = Math.Max(LineHeight, size.Height);
                tools.Arrange(new Rect(0, first + LineSpacing + ((line - size.Height) / 2), Math.Min(size.Width, finalSize.Width), size.Height));
            }
            else
            {
                tools.Arrange(new Rect(finalSize.Width - ControlsWidth - size.Width, (first - size.Height) / 2, size.Width, size.Height));
            }
        }

        return finalSize;
    }
}
