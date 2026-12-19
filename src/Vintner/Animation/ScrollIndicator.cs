using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Vintner.Animation;

/// <summary>
/// Shows a scroll viewer's overlay scroll bars while it scrolls and for a moment after
/// (Themes/ScrollBar.axaml), as macOS and iOS do: the bars say where you are only while you move.
/// </summary>
public static class ScrollIndicator
{
    /// <summary>How long the bars stay after the last scroll step before they fade out.</summary>
    public static readonly TimeSpan Linger = TimeSpan.FromMilliseconds(900);

    private const string ScrollingClass = "Scrolling";

    private static readonly Dictionary<ScrollViewer, IDisposable> Hiding = [];

    private static bool _registered;

    /// <summary>Hooks every scroll viewer in the app; called once at startup.</summary>
    public static void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;
        ScrollViewer.ScrollChangedEvent.AddClassHandler<ScrollViewer>(OnScrollChanged, RoutingStrategies.Bubble);
    }

    private static void OnScrollChanged(ScrollViewer viewer, ScrollChangedEventArgs e)
    {
        // Only the viewer that moved; a change of size or content alone is not a scroll.
        if (e.Source != viewer || (e.OffsetDelta.X == 0 && e.OffsetDelta.Y == 0))
        {
            return;
        }

        viewer.Classes.Set(ScrollingClass, true);
        if (Hiding.Remove(viewer, out var pending))
        {
            pending.Dispose();
        }

        Hiding[viewer] = DispatcherTimer.RunOnce(() =>
        {
            Hiding.Remove(viewer);
            viewer.Classes.Set(ScrollingClass, false);
        }, Linger);
    }
}
