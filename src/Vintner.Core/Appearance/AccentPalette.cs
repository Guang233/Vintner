using System.Globalization;

namespace Vintner.Core.Appearance;

/// <summary>A UI-framework independent 24-bit color.</summary>
public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public static RgbColor FromHex(string hex)
    {
        if (!TryParseHex(hex, out var color))
        {
            throw new FormatException($"Invalid color '{hex}'. Expected #RRGGBB.");
        }

        return color;
    }

    public static bool TryParseHex(string? hex, out RgbColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        var s = hex.Trim().TrimStart('#');
        if (s.Length != 6 || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        color = new RgbColor((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    public override string ToString() => ToHex();
}

/// <summary>An accent-dependent color token, e.g. "accent/default", with its opacity.</summary>
public readonly record struct AccentToken(string Name, RgbColor Color, byte Alpha = 0xFF);

/// <summary>
/// Derives the theme palette from an accent color (docs/06-ui-design.md §2.2).
/// System accent colors can be very light or very dark; they are normalized so
/// that text on and around them stays readable in both light and dark themes.
/// </summary>
public static class AccentPalette
{
    /// <summary>Brand fallback color ("wine red").</summary>
    public static RgbColor Brand { get; } = new(0x8E, 0x2C, 0x48);

    public const double MinLightness = 0.32;
    public const double MaxLightness = 0.60;

    /// <summary>Clamps lightness into a readable range, keeping hue and saturation.</summary>
    public static RgbColor Normalize(RgbColor color)
    {
        var (h, s, l) = ToHsl(color);
        return FromHsl(h, s, Math.Clamp(l, MinLightness, MaxLightness));
    }

    /// <summary>A companion color for secondary highlights: rotated hue, slightly lighter.</summary>
    public static RgbColor DeriveSecondary(RgbColor primary)
    {
        var (h, s, l) = ToHsl(primary);
        return FromHsl((h + 35) % 360, s, Math.Clamp(l + 0.06, 0, MaxLightness + 0.08));
    }

    /// <summary>
    /// The brand ramp from the Figma "wine" primitives, lightest first (100 to 900).
    /// Every accent ramp reuses these lightness steps so that text on accent fills keeps
    /// the contrast of the design in both themes; only hue and saturation follow the source.
    /// </summary>
    private static readonly RgbColor[] BrandRamp =
    [
        new(0xF6, 0xDF, 0xE6), new(0xED, 0xBA, 0xCB), new(0xE0, 0x8F, 0xA9),
        new(0xCF, 0x61, 0x85), new(0xB8, 0x3F, 0x66), new(0x9E, 0x2F, 0x53),
        new(0x8E, 0x2C, 0x48), new(0x6E, 0x22, 0x39), new(0x4D, 0x18, 0x28),
    ];

    /// <summary>
    /// Nine steps (100 to 900) with the hue and saturation of <paramref name="source"/>
    /// and the lightness of the brand ramp. The brand color yields the brand ramp itself.
    /// </summary>
    public static IReadOnlyList<RgbColor> CreateRamp(RgbColor source)
    {
        var (sourceHue, sourceSaturation, _) = ToHsl(source);
        var (brandHue, brandSaturation, _) = ToHsl(Brand);
        return
        [
            .. BrandRamp.Select(step =>
            {
                var (h, s, l) = ToHsl(step);
                var hue = (sourceHue + h - brandHue + 360) % 360;
                return FromHsl(hue, Math.Clamp(sourceSaturation * s / brandSaturation, 0, 1), l);
            }),
        ];
    }

    /// <summary>
    /// The accent color tokens (names as in design/tokens.json) for one theme, from a ramp
    /// made by <see cref="CreateRamp"/>.
    /// </summary>
    public static IReadOnlyList<AccentToken> CreateTokens(IReadOnlyList<RgbColor> ramp, bool dark)
    {
        RgbColor Step(int step) => ramp[(step / 100) - 1];

        return dark
            ?
            [
                new("accent/default", Step(500)),
                new("accent/hover", Step(400)),
                new("accent/pressed", Step(600)),
                new("accent/subtle", Step(900)),
                new("accent/subtle-hover", Step(800)),
                new("accent/subtle-pressed", Step(700)),
                new("text/accent", Step(300)),
                new("effect/focus-glow", Step(300), 0x52),
            ]
            :
            [
                new("accent/default", Step(700)),
                new("accent/hover", Step(800)),
                new("accent/pressed", Step(900)),
                new("accent/subtle", Step(100)),
                new("accent/subtle-hover", Step(200)),
                new("accent/subtle-pressed", Step(300)),
                new("text/accent", Step(700)),
                new("effect/focus-glow", Step(500), 0x3D),
            ];
    }

    public static (double H, double S, double L) ToHsl(RgbColor color)
    {
        var r = color.R / 255d;
        var g = color.G / 255d;
        var b = color.B / 255d;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (max - min < 1e-9)
        {
            return (0, 0, l);
        }

        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h;
        if (max == r)
        {
            h = ((g - b) / d) + (g < b ? 6 : 0);
        }
        else if (max == g)
        {
            h = ((b - r) / d) + 2;
        }
        else
        {
            h = ((r - g) / d) + 4;
        }

        return (h * 60, s, l);
    }

    public static RgbColor FromHsl(double h, double s, double l)
    {
        if (s < 1e-9)
        {
            var v = ToByte(l);
            return new RgbColor(v, v, v);
        }

        var q = l < 0.5 ? l * (1 + s) : l + s - (l * s);
        var p = (2 * l) - q;
        var hk = h / 360;
        return new RgbColor(
            ToByte(HueToRgb(p, q, hk + (1d / 3))),
            ToByte(HueToRgb(p, q, hk)),
            ToByte(HueToRgb(p, q, hk - (1d / 3))));
    }

    private static double HueToRgb(double p, double q, double t)
    {
        if (t < 0)
        {
            t += 1;
        }

        if (t > 1)
        {
            t -= 1;
        }

        if (t < 1d / 6)
        {
            return p + ((q - p) * 6 * t);
        }

        if (t < 1d / 2)
        {
            return q;
        }

        if (t < 2d / 3)
        {
            return p + ((q - p) * ((2d / 3) - t) * 6);
        }

        return p;
    }

    private static byte ToByte(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
}
