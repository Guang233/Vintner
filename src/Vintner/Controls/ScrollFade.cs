using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Vintner.Controls;

/// <summary>
/// Fades the content of a scroll viewer out over its last <see cref="Length"/> pixels at an edge
/// that has more content beyond it, instead of cutting it off there. Each edge fades only while
/// there is something to scroll to in its direction, so a list that fits shows no fade at all.
/// A viewer that only scrolls sideways (a row of chips) fades at its left and right edges.
/// </summary>
public sealed class ScrollFade : AvaloniaObject
{
    /// <summary>How far the fade reaches into the viewport.</summary>
    public const double Length = 24;

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ScrollFade, ScrollViewer, bool>("IsEnabled");

    static ScrollFade()
    {
        IsEnabledProperty.Changed.AddClassHandler<ScrollViewer>((viewer, e) =>
        {
            if (e.NewValue is true)
            {
                viewer.ScrollChanged += OnScrollChanged;
                viewer.SizeChanged += OnSizeChanged;
                Update(viewer);
            }
            else
            {
                viewer.ScrollChanged -= OnScrollChanged;
                viewer.SizeChanged -= OnSizeChanged;
                if (Presenter(viewer) is { } presenter)
                {
                    presenter.OpacityMask = null;
                }
            }
        });
    }

    public static bool GetIsEnabled(ScrollViewer viewer) => viewer.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(ScrollViewer viewer, bool value) => viewer.SetValue(IsEnabledProperty, value);

    private static void OnScrollChanged(object? sender, ScrollChangedEventArgs e) => Update((ScrollViewer)sender!);

    private static void OnSizeChanged(object? sender, SizeChangedEventArgs e) => Update((ScrollViewer)sender!);

    /// <summary>The mask for a viewport: opaque, fading to clear at the edges with more content beyond.</summary>
    internal static IBrush? MaskFor(double offset, double viewport, double extent, bool horizontal = false)
    {
        var above = offset > 0.5;
        var below = offset + viewport < extent - 0.5;
        if ((!above && !below) || viewport <= 0)
        {
            return null;
        }

        var fade = Math.Min(Length / viewport, 0.4);
        var stops = new GradientStops
        {
            new GradientStop(above ? Colors.Transparent : Colors.Black, 0),
            new GradientStop(Colors.Black, above ? fade : 0),
            new GradientStop(Colors.Black, below ? 1 - fade : 1),
            new GradientStop(below ? Colors.Transparent : Colors.Black, 1),
        };
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = horizontal ? new RelativePoint(1, 0, RelativeUnit.Relative) : new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = stops,
        };
    }

    private static void Update(ScrollViewer viewer)
    {
        // The mask goes on the viewport, so the overlay scroll bar itself is not faded.
        if (Presenter(viewer) is { } presenter)
        {
            presenter.OpacityMask = viewer.VerticalScrollBarVisibility == Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
                ? MaskFor(viewer.Offset.X, viewer.Viewport.Width, viewer.Extent.Width, horizontal: true)
                : MaskFor(viewer.Offset.Y, viewer.Viewport.Height, viewer.Extent.Height);
        }
    }

    private static ScrollContentPresenter? Presenter(ScrollViewer viewer) =>
        viewer.GetVisualDescendants().OfType<ScrollContentPresenter>().FirstOrDefault(p => p.TemplatedParent == viewer);
}
