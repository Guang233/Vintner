namespace Vintner.Animation;

/// <summary>
/// How the mascot stands at one moment. Lengths are on its 256 px grid; the body is soft, so
/// it bends and stretches from the ground up while the face goes along.
/// </summary>
/// <param name="Hop">Height above the ground; below 0 it hides behind the ground.</param>
/// <param name="Stretch">Height of the body, 1 at rest; it gets thinner as it gets taller.</param>
/// <param name="Bend">How far the tip leans to the right, the ground staying in place.</param>
/// <param name="Turn">Tilt of the whole body in degrees.</param>
/// <param name="Eyes">1 open, 0 closed; above 1 wide with surprise.</param>
/// <param name="Smile">1 when the eyes are closed with joy.</param>
/// <param name="Sleep">1 when the eyes are closed in sleep.</param>
/// <param name="Snore">How far the "z"s have risen, 0 (none yet) to 1 (gone).</param>
public readonly record struct MascotPose(
    double Hop = 0,
    double Stretch = 1,
    double Bend = 0,
    double Turn = 0,
    double LookX = 0,
    double LookY = 0,
    double Eyes = 1,
    double Smile = 0,
    double Sleep = 0,
    double Snore = 0)
{
    /// <summary>Upright, looking ahead. (<c>new()</c> would be all zeros: a struct skips the defaults above.)</summary>
    public static readonly MascotPose Upright = new(Hop: 0);

    public static MascotPose Lerp(MascotPose a, MascotPose b, double t) => new(
        double.Lerp(a.Hop, b.Hop, t),
        double.Lerp(a.Stretch, b.Stretch, t),
        double.Lerp(a.Bend, b.Bend, t),
        double.Lerp(a.Turn, b.Turn, t),
        double.Lerp(a.LookX, b.LookX, t),
        double.Lerp(a.LookY, b.LookY, t),
        double.Lerp(a.Eyes, b.Eyes, t),
        double.Lerp(a.Smile, b.Smile, t),
        double.Lerp(a.Sleep, b.Sleep, t),
        double.Lerp(a.Snore, b.Snore, t));
}

/// <summary>A short performance: the pose at each second, for <paramref name="Seconds"/>.</summary>
public sealed record MascotAct(double Seconds, Func<double, MascotPose, MascotPose> At)
{
    private const double BlendIn = 0.12;
    private const double BlendOut = 0.25;

    /// <summary>
    /// The pose at <paramref name="time"/>, going from <paramref name="from"/> (wherever the last
    /// act was interrupted) and always ending at <paramref name="rest"/>, so nothing ever jumps.
    /// </summary>
    public MascotPose PoseAt(double time, MascotPose from, MascotPose rest)
    {
        if (time >= Seconds)
        {
            return rest;
        }

        var pose = At(Math.Max(time, 0), rest);
        pose = MascotPose.Lerp(from, pose, Math.Clamp(time / BlendIn, 0, 1));
        return MascotPose.Lerp(rest, pose, Math.Clamp((Seconds - time) / BlendOut, 0, 1));
    }
}

/// <summary>What the mascot does (docs/06-ui-design.md §6.2).</summary>
public static class MascotActs
{
    /// <summary>Jumps up to greet, then waves with its tip, smiling.</summary>
    public static readonly MascotAct Hello = new(2.7, (t, rest) => rest with
    {
        Hop = Leap(t, 0.2, 0.42, 26),
        Stretch = Keys(t, (0, 1), (0.16, 0.84), (0.3, 1.1), (0.5, 1.02), (0.62, 1)) + Wobble(t, 0.62, -0.13, 3.2, 6),
        Bend = Envelope(t, 0.8, 2.2) * 38 * Math.Sin((t - 0.8) * Math.Tau * 1.8),
        Smile = Keys(t, (0.75, 0), (0.95, 1), (2.05, 1), (2.25, 0)),
    });

    /// <summary>Tilts its head to the other side, thinks, and tilts back.</summary>
    public static readonly MascotAct Curious = new(3.2, (t, rest) => rest with
    {
        Turn = Keys(t, (0.1, rest.Turn), (0.6, -rest.Turn), (1.7, -rest.Turn), (2.2, rest.Turn)),
        // The tip is late, and swings past when the body stops.
        Bend = Keys(t, (0.1, 0), (0.35, -20), (0.6, 0), (1.7, 0), (1.95, 20), (2.2, 0)) + Wobble(t, 0.6, 12, 2.6, 5) + Wobble(t, 2.2, -12, 2.6, 5),
        LookY = Keys(t, (0.6, 0), (0.85, -7), (1.5, -7), (1.75, 0)),
        Eyes = Blink(t, 0.25) * Blink(t, 1.9),
    });

    /// <summary>Looks to one side, up, and to the other side; then sighs.</summary>
    public static readonly MascotAct Searching = new(3.8, (t, rest) => rest with
    {
        LookX = Keys(t, (0.1, rest.LookX), (0.45, -rest.LookX), (1.1, -rest.LookX), (1.4, 0), (1.9, 0), (2.25, rest.LookX)),
        LookY = Keys(t, (1.1, 0), (1.4, -12), (1.9, -12), (2.25, 0)),
        Bend = Keys(t, (0.1, 0), (0.5, -16), (1.1, -16), (1.4, 0), (1.9, 0), (2.3, 16), (2.8, 16), (3.1, 0)),
        Stretch = Keys(t, (1.1, 1), (1.45, 1.07), (1.9, 1.07), (2.2, 1), (2.8, 1), (3.0, 1.03), (3.3, 0.93), (3.6, 1)),
        Eyes = Blink(t, 0.25) * Blink(t, 2.05),
    });

    /// <summary>Closes its eyes with joy and jumps twice.</summary>
    public static readonly MascotAct Happy = new(2.3, (t, rest) => rest with
    {
        Smile = Keys(t, (0.1, 0), (0.3, 1)),
        Hop = Leap(t, 0.4, 0.4, 28) + Leap(t, 0.98, 0.36, 20),
        Stretch = Keys(t, (0.15, 1), (0.36, 0.82), (0.5, 1.1), (0.72, 1), (0.88, 0.84), (1.06, 1.08), (1.26, 1), (1.34, 1)) + Wobble(t, 1.34, -0.13, 3.2, 6),
        Bend = Keys(t, (0.4, 0), (0.6, -10), (0.9, 0), (1.16, 10), (1.4, 0)),
    });

    /// <summary>Bounces from foot to foot and looks up: when does it start?</summary>
    public static readonly MascotAct Waiting = new(3.4, (t, rest) => rest with
    {
        Hop = Leap(t, 0.15, 0.3, 11) + Leap(t, 0.55, 0.3, 11) + Leap(t, 0.95, 0.3, 11),
        Turn = Keys(t, (0.1, 0), (0.3, -9), (0.45, -9), (0.7, 9), (0.85, 9), (1.1, -9), (1.25, -9), (1.5, 0)),
        Stretch = Keys(t, (0, 1), (0.12, 0.93), (0.3, 1.04), (0.5, 0.94), (0.7, 1.04), (0.9, 0.94), (1.1, 1.04), (1.3, 0.93), (1.5, 1), (2.2, 1), (2.45, 1.06), (2.9, 0.92), (3.2, 1)),
        LookX = Keys(t, (1.5, 0), (1.75, -14), (2.05, -14), (2.3, 0)),
        LookY = Keys(t, (0.05, rest.LookY), (0.2, 0), (1.5, 0), (1.75, 5), (2.05, 5), (2.4, rest.LookY)),
        Eyes = Blink(t, 1.6) * Blink(t, 2.8),
    });

    /// <summary>Ducks, comes up again, looks around, and jumps out laughing before it hides again.</summary>
    public static readonly MascotAct Peeking = new(4.6, (t, rest) => rest with
    {
        Hop = Keys(t, (0.1, rest.Hop), (0.5, Hidden), (0.85, Hidden), (1.4, rest.Hop), (2.7, rest.Hop), (2.85, rest.Hop - 14), (3.1, 0), (3.7, 0), (4.2, rest.Hop)) + Leap(t, 3.05, 0.42, 26),
        LookX = Keys(t, (1.4, 0), (1.6, -18), (1.95, -18), (2.2, 18), (2.5, 18), (2.7, 0)),
        Stretch = Keys(t, (2.75, 1), (3.0, 1.12), (3.3, 1)) + Wobble(t, 3.47, -0.12, 3.2, 7),
        Smile = Keys(t, (2.95, 0), (3.15, 1), (3.75, 1), (3.95, 0)),
        Eyes = Blink(t, 1.5) * Blink(t, 2.3),
    });

    /// <summary>Breathes in its sleep, letters rising from its head.</summary>
    public static readonly MascotAct Sleepy = new(5.4, (t, rest) => rest with
    {
        Stretch = 1 + (0.045 * Math.Sin(Math.Clamp(t / 5.1, 0, 1) * Math.Tau * 2)),
        Bend = -8 * Math.Sin(Math.Clamp(t / 5.1, 0, 1) * Math.Tau),
        Snore = t is > 0.4 and < 4.9 ? (t - 0.4) / 4.5 : 0,
    });

    /// <summary>Clicked: pressed flat like jelly, wobbles and laughs.</summary>
    public static readonly MascotAct Poked = new(1.5, (t, rest) => Awake(rest) with
    {
        Stretch = Keys(t, (0, 1), (0.1, 0.74), (0.24, 1)) + Wobble(t, 0.24, 0.14, 3.6, 4.5),
        Bend = Wobble(t, 0.1, 16, 2.8, 3.5),
        Smile = Math.Max(rest.Smile, Keys(t, (0.04, 0), (0.14, 1), (1.0, 1), (1.2, 0))),
    });

    /// <summary>Clicked: turns a somersault.</summary>
    public static readonly MascotAct Somersault = new(1.6, (t, rest) => Awake(rest) with
    {
        Hop = Math.Max(rest.Hop, 0) + Leap(t, 0.16, 0.6, 46),
        // Once round is where it started.
        Turn = t < 0.76 ? rest.Turn + Keys(t, (0.16, 0), (0.76, 360)) : rest.Turn,
        Stretch = Keys(t, (0, 1), (0.14, 0.8), (0.3, 1.06), (0.76, 1)) + Wobble(t, 0.76, -0.15, 3.2, 5.5),
        Smile = Math.Max(rest.Smile, Keys(t, (0.05, 0), (0.18, 1), (1.15, 1), (1.32, 0))),
    });

    /// <summary>Clicked: jumps in surprise, eyes wide, then blinks it away.</summary>
    public static readonly MascotAct Startled = new(1.8, (t, rest) => Awake(rest) with
    {
        Hop = Leap(t, 0.05, 0.34, 22),
        Stretch = Keys(t, (0, 1), (0.12, 1.14), (0.34, 1.04), (1.0, 1)) + Wobble(t, 0.39, -0.07, 4, 5),
        Smile = 0,
        LookX = Keys(t, (0, rest.LookX), (0.1, 0), (1.3, 0), (1.5, rest.LookX)),
        Eyes = Keys(t, (0, 1), (0.1, 1.28), (0.8, 1.28), (0.95, 1)) * Blink(t, 1.0) * Blink(t, 1.3),
    });

    /// <summary>Clicked while peeking: ducks, and dares to look again only after a while.</summary>
    public static readonly MascotAct Duck = new(2.4, (t, rest) => rest with
    {
        Hop = Keys(t, (0, rest.Hop), (0.36, Hidden), (1.2, Hidden), (2.1, rest.Hop)),
        LookX = Keys(t, (1.4, 0), (1.7, -10), (1.9, -10), (2.1, 0)),
    });

    /// <summary>Clicked again and again: its eyes go round and it sways.</summary>
    public static readonly MascotAct Dizzy = new(3.2, (t, rest) => Awake(rest) with
    {
        LookX = Envelope(t, 0, 2.9) * 15 * Math.Sin(t * Math.Tau * 1.5),
        LookY = Envelope(t, 0, 2.9) * 10 * Math.Cos(t * Math.Tau * 1.5),
        Turn = rest.Turn + (Envelope(t, 0, 2.9) * 13 * Math.Sin(t * Math.Tau * 0.75)),
        Bend = Envelope(t, 0, 2.9) * 26 * Math.Sin((t * Math.Tau * 0.75) - 0.9),
        Smile = 0,
        Eyes = Keys(t, (0, 1), (0.3, 0.8), (2.5, 0.8), (2.6, 1)) * Blink(t, 2.75),
    });

    /// <summary>Low enough that nothing shows above the ground.</summary>
    private const double Hidden = -200;

    /// <summary>Just a blink, between performances.</summary>
    public static readonly MascotAct Blinks = new(0.4, (t, rest) => rest with { Eyes = Blink(t, 0.13) });

    private static MascotPose Awake(MascotPose rest) => rest with { Sleep = 0, Snore = 0 };

    /// <summary>The value between the two nearest keys, eased in and out.</summary>
    private static double Keys(double t, params ReadOnlySpan<(double Time, double Value)> keys)
    {
        if (t <= keys[0].Time)
        {
            return keys[0].Value;
        }

        for (var i = 1; i < keys.Length; i++)
        {
            if (t < keys[i].Time)
            {
                var x = (t - keys[i - 1].Time) / (keys[i].Time - keys[i - 1].Time);
                return double.Lerp(keys[i - 1].Value, keys[i].Value, x * x * (3 - (2 * x)));
            }
        }

        return keys[^1].Value;
    }

    /// <summary>A jump: up and down again under gravity.</summary>
    private static double Leap(double t, double start, double seconds, double height)
    {
        var x = (t - start) / seconds;
        return x is > 0 and < 1 ? height * 4 * x * (1 - x) : 0;
    }

    /// <summary>Swings around 0 and dies away, starting from 0.</summary>
    private static double Wobble(double t, double start, double size, double perSecond, double damping) =>
        t <= start ? 0 : size * Math.Exp(-damping * (t - start)) * Math.Sin((t - start) * Math.Tau * perSecond);

    private static double Envelope(double t, double start, double end) =>
        t <= start || t >= end ? 0 : Math.Sin((t - start) / (end - start) * Math.PI);

    private static double Blink(double t, double middle) => Keys(t, (middle - 0.09, 1), (middle, 0), (middle + 0.13, 1));
}
