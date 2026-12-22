using Avalonia.Animation;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Vintner.Animation;

/// <summary>
/// Fades one fill into another. Avalonia's <see cref="BrushTransition"/> mixes the colour channels
/// without regard to their opacity, so going from a faint wash (hover is black at 4 %) to a solid
/// tint passes through a grey that is in neither: the row blinks. Here each colour counts as much
/// as it is opaque, which looks the same as cross-fading the two fills.
/// </summary>
public sealed class FillTransition : InterpolatingTransitionBase<IBrush?>
{
    protected override IBrush? Interpolate(double progress, IBrush? from, IBrush? to)
    {
        if (from is not (null or ISolidColorBrush) || to is not (null or ISolidColorBrush))
        {
            return to;
        }

        return new ImmutableSolidColorBrush(Mix(progress, ColorOf(from), ColorOf(to)));
    }

    internal static Color Mix(double progress, Color from, Color to)
    {
        // Springs run past the end; colours do not.
        var p = Math.Clamp(progress, 0, 1);
        var a = from.A * (1 - p);
        var b = to.A * p;
        var alpha = a + b;
        if (alpha <= 0)
        {
            return Colors.Transparent;
        }

        byte Channel(byte x, byte y) => (byte)Math.Round(((x * a) + (y * b)) / alpha);
        return Color.FromArgb((byte)Math.Round(alpha), Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));
    }

    private static Color ColorOf(IBrush? brush) =>
        brush is ISolidColorBrush solid ? Color.FromArgb((byte)Math.Round(solid.Color.A * solid.Opacity), solid.Color.R, solid.Color.G, solid.Color.B) : Colors.Transparent;
}
