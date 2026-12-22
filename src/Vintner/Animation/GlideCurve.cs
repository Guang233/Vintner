using Avalonia.Animation.Easings;

namespace Vintner.Animation;

/// <summary>
/// The curve for one large thing crossing the window: it gathers speed, passes smoothly and
/// arrives without a stop. A spring from rest is at its fastest after a sixth of a period, about
/// 60 ms, which is right for a small control answering the pointer, but makes something that
/// travels hundreds of pixels seem to jump and then creep. This is a chain of three equal
/// lags, so it starts gently, its top speed is lower and its tail shorter.
/// </summary>
/// <param name="settle">When it is within 0.1 % of the target.</param>
public sealed class GlideCurve(TimeSpan settle) : Easing
{
    private const double SettleAt = 11.23; // of the unit curve below

    public TimeSpan Duration { get; } = settle;

    public override double Ease(double progress)
    {
        if (progress <= 0)
        {
            return 0;
        }

        if (progress >= 1)
        {
            return 1;
        }

        var x = progress * SettleAt;
        return 1 - (Math.Exp(-x) * (1 + x + (x * x / 2)));
    }

    /// <summary>The position after <paramref name="elapsed"/>.</summary>
    public double At(TimeSpan elapsed) => Ease(elapsed / Duration);
}
