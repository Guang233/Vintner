using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Vintner.Animation;

/// <summary>
/// Gives every popup the entrance designed for it (docs/06-ui-design.md §6.1): a select's list
/// unfolds from its field, a menu grows from the corner it is anchored to, a flyout drops from
/// its button, a tooltip only rises a little. A popup closes at once, so nothing waits for it; a
/// picture of it fades out in its place.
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
                child.DetachedFromVisualTree -= OnClosed; // reopened before it was ever taken down
                child.DetachedFromVisualTree += OnClosed;
            }
        });
    }

    // Raised while the content is being taken out of its popup: what it shows is still laid out,
    // and the popup is still where it was in the window.
    private static void OnClosed(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not Control child)
        {
            return;
        }

        child.DetachedFromVisualTree -= OnClosed;
        if (Choreo.IsInstant(child)
            || child.GetVisualParent() is not null // the whole window is going, not only the popup
            || (child.Parent as Popup)?.PlacementTarget is { } target && !target.IsAttachedToVisualTree() // or what it belonged to
            || e.AttachmentPoint is not Visual from
            || from.FindAncestorOfType<OverlayPopupHost>(includeSelf: true) is not { } host
            || host.GetVisualParent() is not Canvas layer
            || from.TranslatePoint(child.Bounds.Position, layer) is not { } at
            || PictureOf(child, TopLevel.GetTopLevel(layer)?.RenderScaling ?? 1) is not var (picture, bitmap))
        {
            return;
        }

        Canvas.SetLeft(picture, at.X);
        Canvas.SetTop(picture, at.Y);
        layer.Children.Insert(0, picture); // beneath whatever opens next
        Dispatcher.UIThread.Post(() => picture.Opacity = 0, DispatcherPriority.Render);
        DispatcherTimer.RunOnce(
            () =>
            {
                layer.Children.Remove(picture);
                bitmap.Dispose();
            },
            Moves.PopupLeave + TimeSpan.FromMilliseconds(50));
    }

    /// <summary>What <paramref name="child"/> looks like now, on an island of the same shape and shadow.</summary>
    private static (Border Picture, RenderTargetBitmap Bitmap)? PictureOf(Control child, double scaling)
    {
        var size = child.Bounds.Size;
        if (size.Width < 1 || size.Height < 1)
        {
            return null;
        }

        var bitmap = new RenderTargetBitmap(PixelSize.FromSize(size, scaling), new Vector(96, 96) * scaling);
        bitmap.Render(child);
        var picture = new Border
        {
            Name = "ClosingPopup",
            Width = size.Width,
            Height = size.Height,
            IsHitTestVisible = false,
            Child = new Image { Source = bitmap, Stretch = Stretch.Fill },
            Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = Moves.PopupLeave }],
        };
        if (child is Border island)
        {
            // Its shadow lies outside its bounds, so the bitmap only has the bit in the corners.
            var image = picture.Child;
            picture.Child = null;
            picture.Child = new Border { CornerRadius = island.CornerRadius, ClipToBounds = true, Child = image };
            picture.CornerRadius = island.CornerRadius;
            picture.BoxShadow = island.BoxShadow;
        }

        return (picture, bitmap);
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
