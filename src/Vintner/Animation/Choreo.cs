using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Diagnostics;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace Vintner.Animation;

/// <summary>
/// One designed entrance: where an element comes from (offset, scale, opacity), which curve
/// carries the movement and how long the fade takes. Each place in the app has its own
/// (docs/06-ui-design.md §6.1); this only describes them, <see cref="Choreo"/> plays them.
/// </summary>
/// <param name="Curve">Carries offset and scale; the fade has its own, shorter clock.</param>
/// <param name="Fade">How long the opacity takes to reach 1.</param>
/// <param name="AsPicture">For whole pages: the content of the (content) control is drawn once and moved as a picture.</param>
public sealed record Entrance(
    SettlingCurve Curve,
    TimeSpan Fade,
    double X = 0,
    double Y = 0,
    double Scale = 1,
    double Opacity = 0,
    double Rotate = 0,
    RelativePoint? Origin = null,
    bool AsPicture = false)
{
    public bool Moves => X != 0 || Y != 0 || Scale != 1 || Rotate != 0;

    /// <summary>The same entrance mirrored (from the other side), for direction-aware moves.</summary>
    public Entrance Mirrored => this with { X = -X, Y = -Y };

    internal string StartTransform =>
        FormattableString.Invariant($"translate({X}px, {Y}px) scale({Scale}) rotate({Rotate}deg)");
}

/// <summary>
/// Plays <see cref="Entrance"/>s through transitions, so an entrance that is interrupted (the
/// user switches again) carries on from where it is instead of jumping. With reduced motion
/// only the fade remains, shortened; tests can make every entrance instant.
/// </summary>
public static class Choreo
{
    /// <summary>The fade that replaces every movement under reduced motion.</summary>
    public static readonly TimeSpan ReducedFade = TimeSpan.FromMilliseconds(160);

    /// <summary>Entrances finish at once (UI tests set this so screenshots show finished layouts).</summary>
    public static bool Instant { get; set; }

    /// <summary>Whether entrances on <paramref name="visual"/> finish at once (see <see cref="MotionScope"/>).</summary>
    public static bool IsInstant(Visual visual) => Instant && !MotionScope.GetForce(visual);

    private static readonly CubicEaseOut FadeEasing = new();

    /// <summary>Plays <paramref name="entrance"/> on <paramref name="visual"/> after <paramref name="delay"/>.</summary>
    /// <remarks>
    /// Takes over the visual's opacity and render transform while it plays and hands them back to
    /// its styles when it is over (so a pressed button still shrinks, a disabled one still dims);
    /// its other transitions (a pill's background, a row's hover) keep working throughout.
    /// </remarks>
    public static void Enter(Visual visual, Entrance entrance, TimeSpan delay = default)
    {
        ArgumentNullException.ThrowIfNull(visual);
        ArgumentNullException.ThrowIfNull(entrance);
        var state = States.GetValue(visual, Capture);
        state.Timer?.Dispose();
        if (IsInstant(visual))
        {
            Finish(visual, state);
            return;
        }

        var own = Others(visual);
        visual.Transitions = own;
        var reduced = Motion.Reduced;
        var fade = reduced ? ReducedFade : entrance.Fade;
        var transitions = new Transitions();
        transitions.AddRange(own);
        transitions.Add(new DoubleTransition
        {
            Property = Visual.OpacityProperty,
            Duration = fade,
            Delay = reduced ? TimeSpan.Zero : delay,
            Easing = FadeEasing,
        });
        var length = (reduced ? TimeSpan.Zero : delay) + fade;
        if (!reduced && entrance.Moves)
        {
            transitions.Add(new TransformOperationsTransition
            {
                Property = Visual.RenderTransformProperty,
                Duration = entrance.Curve.Duration,
                Delay = delay,
                Easing = entrance.Curve,
            });
            length = TimeSpan.FromTicks(Math.Max(length.Ticks, (delay + entrance.Curve.Duration).Ticks));
        }

        // Not the visual itself: its own opacity and transform would have the picture redrawn every frame.
        if (entrance is { AsPicture: true, Moves: true } && !reduced && visual is ContentControl { Presenter: { } content })
        {
            state.Picture = content;
            content.CacheMode ??= new BitmapCache();
        }

        visual.Opacity = entrance.Opacity;
        visual.RenderTransformOrigin = entrance.Origin ?? RelativePoint.Center;
        visual.RenderTransform = reduced || !entrance.Moves ? TransformOperations.Identity : TransformOperations.Parse(entrance.StartTransform);

        // The start state has to reach the screen before the transitions take it to rest.
        Dispatcher.UIThread.Post(() =>
        {
            if (!States.TryGetValue(visual, out var current) || current != state)
            {
                return; // settled before it began
            }

            visual.Transitions = transitions;
            visual.Opacity = 1;
            visual.RenderTransform = TransformOperations.Identity;
        }, DispatcherPriority.Render);
        state.Timer = DispatcherTimer.RunOnce(() => Finish(visual, state), length + TimeSpan.FromMilliseconds(50));
    }

    /// <summary>Whether an entrance is playing on <paramref name="visual"/>.</summary>
    public static bool IsPlaying(Visual visual) => States.TryGetValue(visual, out _);

    /// <summary>Ends the entrance playing on <paramref name="visual"/>, if any: it is at rest at once.</summary>
    public static void Settle(Visual visual)
    {
        ArgumentNullException.ThrowIfNull(visual);
        if (States.TryGetValue(visual, out var state))
        {
            Finish(visual, state);
        }
    }

    /// <summary>What a visual had before its first entrance, to give back when the last one ends.</summary>
    private sealed class State
    {
        public required Transitions? LocalTransitions { get; init; }

        public required bool HadLocalTransitions { get; init; }

        public IDisposable? Timer { get; set; }

        /// <summary>What is drawn from a picture meanwhile.</summary>
        public Visual? Picture { get; set; }
    }

    private static readonly ConditionalWeakTable<Visual, State> States = [];

    private static State Capture(Visual visual)
    {
        var local = visual.GetDiagnostic(Visual.TransitionsProperty).Priority == BindingPriority.LocalValue;
        return new State { HadLocalTransitions = local, LocalTransitions = local ? visual.Transitions : null };
    }

    /// <summary>Hands opacity, transform and transitions back to the visual's own values and styles.</summary>
    private static void Finish(Visual visual, State state)
    {
        state.Timer?.Dispose();
        States.Remove(visual);
        state.Picture?.ClearValue(Visual.CacheModeProperty);
        if (state.HadLocalTransitions)
        {
            visual.Transitions = state.LocalTransitions;
        }
        else
        {
            visual.ClearValue(Visual.TransitionsProperty);
        }

        visual.ClearValue(Visual.OpacityProperty);
        visual.ClearValue(Visual.RenderTransformProperty);
        visual.ClearValue(Visual.RenderTransformOriginProperty);
    }

    /// <summary>The visual's current transitions (local or from its style) for anything but opacity and transform.</summary>
    private static Transitions Others(Visual visual)
    {
        var others = new Transitions();
        if (visual.Transitions is { } current)
        {
            others.AddRange(current.Where(t => t is not TransitionBase b
                || (b.Property != Visual.OpacityProperty && b.Property != Visual.RenderTransformProperty)));
        }

        return others;
    }

    /// <summary>The delay of the <paramref name="index"/>th element of a cascade, capped so long lists do not drag.</summary>
    public static TimeSpan Stagger(int index, TimeSpan step, int max = 10) =>
        TimeSpan.FromTicks(step.Ticks * Math.Clamp(index, 0, max));
}
