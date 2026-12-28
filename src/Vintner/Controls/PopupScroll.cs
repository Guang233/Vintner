using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Vintner.Controls;

/// <summary>
/// Keeps the page still while a popup opens. A select asks for its chosen item to be scrolled into
/// view; the request also reaches the page the select is on, and the list, not in its place yet, seems
/// to be at the very top of the window. What is in a popup only scrolls within it.
/// </summary>
public static class PopupScroll
{
    private static bool _registered;

    /// <summary>Covers every popup in the app; called once at startup.</summary>
    public static void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;
        Control.RequestBringIntoViewEvent.AddClassHandler<OverlayPopupHost>((_, e) => e.Handled = true);
        Control.RequestBringIntoViewEvent.AddClassHandler<PopupRoot>((_, e) => e.Handled = true);
    }
}
