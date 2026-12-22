using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Vintner.Services;

/// <summary>
/// The one color a picture is remembered by, for surfaces that belong to a game but are no place
/// for the picture itself (the collapsed detail hero).
/// </summary>
public static class ArtworkColor
{
    private const int Hues = 18;
    private const int Width = 48;

    /// <summary>The picture's leading color as it is in the picture, or null when it has none to speak of (black and white, gray).</summary>
    public static Color? Of(Bitmap picture)
    {
        var size = new PixelSize(Width, Math.Max(1, (int)Math.Round((double)Width * picture.PixelSize.Height / picture.PixelSize.Width)));
        using var small = picture.CreateScaledBitmap(size, BitmapInterpolationMode.MediumQuality);
        var stride = size.Width * 4;
        var pixels = new byte[stride * size.Height];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            small.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), pixels.Length, stride);
        }
        finally
        {
            handle.Free();
        }

        var redFirst = small.Format == PixelFormats.Rgba8888;
        return Of(Enumerable.Range(0, size.Width * size.Height).Select(i => redFirst
            ? Color.FromRgb(pixels[i * 4], pixels[(i * 4) + 1], pixels[(i * 4) + 2])
            : Color.FromRgb(pixels[(i * 4) + 2], pixels[(i * 4) + 1], pixels[i * 4])));
    }

    /// <summary>
    /// Pixels vote for their hue with their chroma, so a vivid part outweighs a larger dull one;
    /// the color is the average of the winning hue and its neighbours, never a mix of different
    /// hues (which would be gray).
    /// </summary>
    internal static Color? Of(IEnumerable<Color> pixels)
    {
        Span<double> votes = stackalloc double[Hues], r = stackalloc double[Hues], g = stackalloc double[Hues], b = stackalloc double[Hues];
        var count = 0;
        foreach (var p in pixels)
        {
            count++;
            var chroma = (Math.Max(p.R, Math.Max(p.G, p.B)) - Math.Min(p.R, Math.Min(p.G, p.B))) / 255.0;
            var bin = (int)(p.ToHsl().H / 360 * Hues) % Hues;
            votes[bin] += chroma;
            r[bin] += p.R * chroma;
            g[bin] += p.G * chroma;
            b[bin] += p.B * chroma;
        }

        double Around(Span<double> values, int bin) => values[(bin + Hues - 1) % Hues] + values[bin] + values[(bin + 1) % Hues];
        var best = 0;
        for (var i = 1; i < Hues; i++)
        {
            if (Around(votes, i) > Around(votes, best))
            {
                best = i;
            }
        }

        var total = Around(votes, best);
        return count == 0 || total / count < 0.02
            ? null
            : Color.FromRgb((byte)(Around(r, best) / total), (byte)(Around(g, best) / total), (byte)(Around(b, best) / total));
    }

    /// <summary>A quiet sideways gradient in <paramref name="color"/> that white text reads well on, whatever the color was.</summary>
    public static IBrush Surface(Color? color)
    {
        var hsl = color?.ToHsl();
        Color Shade(double lightness) => hsl is { } c
            ? new HslColor(1, c.H, Math.Clamp(c.S, 0.25, 0.5), lightness).ToRgb()
            : new HslColor(1, 240, 0.04, lightness).ToRgb();
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Shade(0.30), 0), new GradientStop(Shade(0.17), 1) },
        }.ToImmutable();
    }
}
