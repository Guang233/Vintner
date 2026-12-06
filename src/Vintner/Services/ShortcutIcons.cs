using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Vintner.Core.Platform;
using Vintner.ViewModels.Library;

namespace Vintner.Services;

/// <summary>Square PNG icons for desktop entries, cut from the cover (or the placeholder artwork).</summary>
public static class ShortcutIcons
{
    private const int Size = 256;

    public static string Render(GameItemViewModel item, IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(paths);
        var path = Path.Combine(paths.DataDirectory, "media", "icons", $"{item.Id:N}.png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var target = new RenderTargetBitmap(new PixelSize(Size, Size));
        using (var context = target.CreateDrawingContext())
        {
            var bounds = new Rect(0, 0, Size, Size);
            using (context.PushClip(new RoundedRect(bounds, 40)))
            {
                if (item.Game.Cover?.LocalPath is { } cover && File.Exists(cover) && TryLoad(cover) is { } bitmap)
                {
                    using (bitmap)
                    {
                        // Centre crop to a square.
                        var side = Math.Min(bitmap.Size.Width, bitmap.Size.Height);
                        var source = new Rect((bitmap.Size.Width - side) / 2, (bitmap.Size.Height - side) / 3, side, side);
                        context.DrawImage(bitmap, source, bounds);
                    }
                }
                else
                {
                    context.FillRectangle(item.CoverBrush, bounds);
                    var text = new FormattedText(item.Initials, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                        new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), 96, Brushes.White);
                    context.DrawText(text, new Point((Size - text.Width) / 2, (Size - text.Height) / 2));
                }
            }
        }

        target.Save(path, PngBitmapEncoderOptions.Default);
        return path;
    }

    private static Bitmap? TryLoad(string path)
    {
        try
        {
            return new Bitmap(path);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}
