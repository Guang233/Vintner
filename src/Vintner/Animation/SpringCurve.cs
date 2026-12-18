using Avalonia.Animation.Easings;

namespace Vintner.Animation;

/// <summary>
/// A damped spring (mass 1, from rest) described the way iOS and Figma describe it:
/// <see cref="Response"/> is the period of the undamped oscillation in seconds and
/// <see cref="DampingRatio"/> is 1 for no overshoot, below 1 for a bounce.
/// </summary>
/// <remarks>
/// Avalonia's own <see cref="SpringEasing"/> treats the animation progress as seconds,
/// so its curve changes with the animation duration and may stop before the spring
/// settles. This easing instead maps progress onto the spring's own settle time:
/// give the animation <see cref="Duration"/> and the motion matches the Figma prototype.
/// </remarks>
public sealed class SpringCurve : Easing
{
    /// <summary>The spring counts as settled once it stays within this distance of the target (0.1 %).</summary>
    private const double SettleTolerance = 0.001;

    private double _response = 0.45;
    private double _dampingRatio = 1;
    private Func<double, double>? _position;
    private double _settleSeconds;

    public SpringCurve()
    {
    }

    public SpringCurve(double response, double dampingRatio)
    {
        Response = response;
        DampingRatio = dampingRatio;
    }

    /// <summary>Seconds per undamped oscillation; larger is slower.</summary>
    public double Response
    {
        get => _response;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _response = value;
            _position = null;
        }
    }

    /// <summary>1 settles without overshoot; 0.7 overshoots by about 4.6 %.</summary>
    public double DampingRatio
    {
        get => _dampingRatio;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _dampingRatio = value;
            _position = null;
        }
    }

    /// <summary>Stiffness for mass 1, as Figma shows it: (2π / response)².</summary>
    public double Stiffness => Math.Pow(2 * Math.PI / Response, 2);

    /// <summary>Damping coefficient for mass 1, as Figma shows it: 4π · ratio / response.</summary>
    public double Damping => 4 * Math.PI * DampingRatio / Response;

    /// <summary>How long the animation should run for this curve to finish at rest.</summary>
    public TimeSpan Duration
    {
        get
        {
            Build();
            return TimeSpan.FromSeconds(_settleSeconds);
        }
    }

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

        Build();
        return _position!(progress * _settleSeconds);
    }

    /// <summary>Position of the spring at <paramref name="seconds"/> (0 at rest, 1 is the target).</summary>
    public double PositionAt(double seconds)
    {
        Build();
        return _position!(seconds);
    }

    private void Build()
    {
        if (_position is not null)
        {
            return;
        }

        var omega = 2 * Math.PI / Response;
        var zeta = DampingRatio;
        Func<double, double> position;
        if (zeta < 1)
        {
            var dampedOmega = omega * Math.Sqrt(1 - zeta * zeta);
            var decay = zeta * omega;
            position = t => 1 - Math.Exp(-decay * t) * (Math.Cos(dampedOmega * t) + decay / dampedOmega * Math.Sin(dampedOmega * t));
        }
        else if (zeta == 1)
        {
            position = t => 1 - Math.Exp(-omega * t) * (1 + omega * t);
        }
        else
        {
            var root = Math.Sqrt(zeta * zeta - 1);
            var fast = -omega * (zeta + root);
            var slow = -omega * (zeta - root);
            position = t => 1 - (fast * Math.Exp(slow * t) - slow * Math.Exp(fast * t)) / (fast - slow);
        }

        // Last millisecond at which the spring is still visibly away from the target.
        const double step = 0.001;
        var settle = step;
        for (var t = step; t < 10; t += step)
        {
            if (Math.Abs(position(t) - 1) > SettleTolerance)
            {
                settle = t + step;
            }
        }

        _settleSeconds = settle;
        _position = position;
    }
}

/// <summary>
/// The three springs of the design system (docs/06-ui-design.md §6, design/tokens.json).
/// Use with transitions as <c>Easing="{x:Static anim:Springs.Snappy}"</c>
/// and <c>Duration="{x:Static anim:Springs.SnappyDuration}"</c>.
/// </summary>
public static class Springs
{
    /// <summary>Presses, toggles, tabs, hover.</summary>
    public static SpringCurve Snappy { get; } = new(0.30, 0.86);

    /// <summary>Page changes, dialogs, sidebar, tab content, hero collapse.</summary>
    public static SpringCurve Smooth { get; } = new(0.45, 1.0);

    /// <summary>Cover lift, launch button morph, toasts, the selection drop settling, badges.</summary>
    public static SpringCurve Bouncy { get; } = new(0.50, 0.70);

    public static TimeSpan SnappyDuration => Snappy.Duration;

    public static TimeSpan SmoothDuration => Smooth.Duration;

    public static TimeSpan BouncyDuration => Bouncy.Duration;
}
