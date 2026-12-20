using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Material.Icons;
using Vintner.Core.Appearance;

namespace Vintner.Services;

/// <summary>
/// Vintner's icon, drawn rather than shipped as an image: the wine glass of the sidebar's brand in
/// white on a wine-red rounded square. The window and the tray use it.
/// </summary>
internal static class AppIcon
{
    private static Bitmap? _window, _tray;

    /// <summary>For the window (task bar, Alt+Tab): large, the system scales it down.</summary>
    public static Bitmap Window => _window ??= Render(256);

    /// <summary>For the tray, where icons are 16 to 48 px.</summary>
    public static Bitmap Tray => _tray ??= Render(64);

    public static Bitmap Render(int size)
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(size, size));
        using (var context = bitmap.CreateDrawingContext())
        {
            var brand = AccentPalette.Brand;
            context.DrawRectangle(
                new SolidColorBrush(Color.FromRgb(brand.R, brand.G, brand.B)),
                null,
                new RoundedRect(new Rect(0, 0, size, size), size * 0.24));

            // Material icons are drawn on a 24 px grid.
            var glyph = size * 0.66;
            var geometry = StreamGeometry.Parse(MaterialIconDataProvider.GetData(MaterialIconKind.GlassWine));
            var offset = (size - glyph) / 2;
            using (context.PushTransform(Matrix.CreateScale(glyph / 24, glyph / 24) * Matrix.CreateTranslation(offset, offset)))
            {
                context.DrawGeometry(Brushes.White, null, geometry);
            }
        }

        return bitmap;
    }
}
