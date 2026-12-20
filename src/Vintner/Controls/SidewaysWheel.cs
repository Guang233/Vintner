using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Vintner.Controls;

/// <summary>
/// Lets an ordinary (vertical) mouse wheel scroll a row that only scrolls sideways, such as the
/// library's filter and tag chips or a strip of screenshots. Avalonia only turns the wheel
/// sideways with Shift held, so without this a mouse cannot move such a row at all; a
/// trackpad's own sideways movement is left to the scroll viewer as before.
/// </summary>
public static class SidewaysWheel
{
    /// <summary>How far one wheel notch moves the row, the same step as vertical scrolling.</summary>
    public const double Step = 50;

    private static bool _registered;

    /// <summary>Hooks every scroll viewer in the app; called once at startup.</summary>
    public static void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;
        InputElement.PointerWheelChangedEvent.AddClassHandler<ScrollViewer>(OnWheel, RoutingStrategies.Tunnel);
    }

    /// <summary>The new horizontal offset for a wheel turn, or null when the wheel is not ours to turn sideways.</summary>
    internal static double? OffsetFor(ScrollViewer viewer, Vector delta)
    {
        var sidewaysOnly = viewer.VerticalScrollBarVisibility == Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
                           || viewer.Extent.Height <= viewer.Viewport.Height;
        if (!sidewaysOnly || delta.X != 0 || delta.Y == 0 || viewer.Extent.Width <= viewer.Viewport.Width)
        {
            return null;
        }

        return Math.Clamp(viewer.Offset.X - (delta.Y * Step), 0, viewer.Extent.Width - viewer.Viewport.Width);
    }

    private static void OnWheel(ScrollViewer viewer, PointerWheelEventArgs e)
    {
        if (e.Handled || OffsetFor(viewer, e.Delta) is not { } x)
        {
            return;
        }

        // At either end the wheel goes on to the page around the row.
        if (x != viewer.Offset.X)
        {
            viewer.Offset = viewer.Offset.WithX(x);
            e.Handled = true;
        }
    }
}
