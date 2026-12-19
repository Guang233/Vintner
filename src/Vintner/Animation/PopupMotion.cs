using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Vintner.Animation;

/// <summary>
/// Gives every popup the entrance designed for it (docs/06-ui-design.md §6.1): a select's list
/// unfolds from its field, a menu grows from the corner it is anchored to, a flyout drops from
/// its button, a tooltip only rises a little. Closing stays instant, so nothing lingers.
/// </summary>
public static class PopupMotion
{
    private static bool _registered;

    /// <summary>Hooks every popup in the app; called once at startup.</summary>
    public static void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;
        Popup.IsOpenProperty.Changed.AddClassHandler<Popup>((popup, e) =>
        {
            if (e.NewValue is true && popup.Child is { } child && MoveFor(popup) is { } move)
            {
                Choreo.Enter(child, move);
            }
        });
    }

    /// <summary>The entrance of <paramref name="popup"/>, or null for popups that are not ours to animate.</summary>
    internal static Entrance? MoveFor(Popup popup) => popup.Child switch
    {
        ToolTip => Moves.Tooltip,
        MenuFlyoutPresenter or ContextMenu => Moves.Menu with { Origin = OriginOf(popup.Placement) },
        FlyoutPresenter => (Above(popup.Placement) ? Moves.Flyout.Mirrored : Moves.Flyout) with { Origin = OriginOf(popup.Placement) },
        _ when popup.TemplatedParent is ComboBox => Moves.DropDown,
        _ when popup.TemplatedParent is MenuItem => Moves.Menu with { Origin = OriginOf(PlacementMode.RightEdgeAlignedTop) },
        _ => null,
    };

    private static bool Above(PlacementMode placement) =>
        placement is PlacementMode.Top or PlacementMode.TopEdgeAlignedLeft or PlacementMode.TopEdgeAlignedRight;

    /// <summary>The corner (or edge) of the popup that touches what opened it.</summary>
    internal static RelativePoint OriginOf(PlacementMode placement)
    {
        var (x, y) = placement switch
        {
            PlacementMode.Pointer => (0.0, 0.0),
            PlacementMode.Bottom => (0.5, 0.0),
            PlacementMode.Top => (0.5, 1.0),
            PlacementMode.Left => (1.0, 0.5),
            PlacementMode.Right => (0.0, 0.5),
            PlacementMode.BottomEdgeAlignedLeft or PlacementMode.RightEdgeAlignedTop => (0.0, 0.0),
            PlacementMode.BottomEdgeAlignedRight or PlacementMode.LeftEdgeAlignedTop => (1.0, 0.0),
            PlacementMode.TopEdgeAlignedLeft or PlacementMode.RightEdgeAlignedBottom => (0.0, 1.0),
            PlacementMode.TopEdgeAlignedRight or PlacementMode.LeftEdgeAlignedBottom => (1.0, 1.0),
            _ => (0.5, 0.5),
        };
        return new RelativePoint(x, y, RelativeUnit.Relative);
    }
}
