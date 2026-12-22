using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Vintner.Services;

/// <summary>
/// Vintner's icon: a drop of wine with two eyes, drawn rather than shipped as an image. The files
/// in <c>packaging</c> show the same shapes (docs/06-ui-design.md §2). It is deliberately no glass,
/// which would be taken for Wine.
/// </summary>
internal static class AppIcon
{
    /// <summary>The drop on a 256 px grid.</summary>
    public const string Body = "M146 33C159 30 167 40 162 51C157 63 164 75 177 87C199 106 213 129 213 155C213 197 176 224 128 224C80 224 43 197 43 155C43 101 95 45 146 33Z";

    /// <summary>For 24 px and less: larger, with a thicker tip.</summary>
    public const string SmallBody = "M144 24C161 20 172 33 166 47C161 60 168 71 181 83C205 104 220 128 220 156C220 202 180 232 128 232C76 232 36 202 36 156C36 98 90 37 144 24Z";

    private static readonly Color Wine = Color.FromRgb(0x86, 0x29, 0x4F);
    private static readonly Color Cream = Color.FromRgb(0xFF, 0xF3, 0xEE);

    private static Bitmap? _window, _tray;

    /// <summary>The drop alone with its eyes cut out, in one color beside the name.</summary>
    public static Geometry Glyph { get; } = StreamGeometry.Parse($"F0 {SmallBody} {Eye(94, 154, 17, 26)} {Eye(164, 154, 17, 26)}");

    private static Geometry Large { get; } = StreamGeometry.Parse($"F0 {Body} {Eye(97, 153, 13, 20.5)} {Eye(159, 153, 13, 20.5)}");

    /// <summary>For the window (task bar, Alt+Tab): large, the system scales it down.</summary>
    public static Bitmap Window => _window ??= Render(256);

    /// <summary>For the tray, where icons are 16 to 48 px.</summary>
    public static Bitmap Tray => _tray ??= Render(64, small: true);

    public static Bitmap Render(int size, bool small = false)
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(size, size));
        using (var context = bitmap.CreateDrawingContext())
        using (context.PushTransform(Matrix.CreateScale(size / 256d, size / 256d)))
        {
            context.DrawRectangle(new SolidColorBrush(Cream), null, new RoundedRect(new Rect(0, 0, 256, 256), 60));
            context.DrawGeometry(new SolidColorBrush(Wine), null, small ? Glyph : Large);
        }

        return bitmap;
    }

    private static string Eye(double x, double y, double radiusX, double radiusY) => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"M{x - radiusX} {y}A{radiusX} {radiusY} 0 1 0 {x + radiusX} {y}A{radiusX} {radiusY} 0 1 0 {x - radiusX} {y}Z");
}
