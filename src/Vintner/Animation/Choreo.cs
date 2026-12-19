using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace Vintner.Animation;

/// <summary>
/// One designed entrance: where an element comes from (offset, scale, opacity), which spring
/// carries the movement and how long the fade takes. Each place in the app has its own
/// (docs/06-ui-design.md §6.1); this only describes them, <see cref="Choreo"/> plays them.
/// </summary>
/// <param name="Spring">Carries offset and scale; the fade has its own, shorter clock.</param>
/// <param name="Fade">How long the opacity takes to reach 1.</param>
public sealed record Entrance(
    SpringCurve Spring,
    TimeSpan Fade,
    double X = 0,
    double Y = 0,
    double Scale = 1,
    double Opacity = 0,
    double Rotate = 0,
    RelativePoint? Origin = null)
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

    private static readonly CubicEaseOut FadeEasing = new();

    /// <summary>Plays <paramref name="entrance"/> on <paramref name="visual"/> after <paramref name="delay"/>.</summary>
    /// <remarks>
    /// Takes over the visual's opacity and render transform; its other transitions (a pill's
    /// background, a row's hover) are kept.
    /// </remarks>
    public static void Enter(Visual visual, Entrance entrance, TimeSpan delay = default)
    {
        ArgumentNullException.ThrowIfNull(visual);
        ArgumentNullException.ThrowIfNull(entrance);
        var own = Others(visual);
        visual.Transitions = own;
        if (Instant)
        {
            visual.Opacity = 1;
            visual.RenderTransform = TransformOperations.Identity;
            return;
        }

        var reduced = Motion.Reduced;
        var transitions = new Transitions();
        transitions.AddRange(own);
        transitions.Add(
            new DoubleTransition
            {
                Property = Visual.OpacityProperty,
                Duration = reduced ? ReducedFade : entrance.Fade,
                Delay = reduced ? TimeSpan.Zero : delay,
                Easing = FadeEasing,
            });
        if (!reduced && entrance.Moves)
        {
            transitions.Add(new TransformOperationsTransition
            {
                Property = Visual.RenderTransformProperty,
                Duration = entrance.Spring.Duration,
                Delay = delay,
                Easing = entrance.Spring,
            });
        }

        visual.Opacity = entrance.Opacity;
        visual.RenderTransformOrigin = entrance.Origin ?? RelativePoint.Center;
        visual.RenderTransform = reduced || !entrance.Moves ? TransformOperations.Identity : TransformOperations.Parse(entrance.StartTransform);

        // The start state has to reach the screen before the transitions take it to rest.
        Dispatcher.UIThread.Post(() =>
        {
            visual.Transitions = transitions;
            visual.Opacity = 1;
            visual.RenderTransform = TransformOperations.Identity;
        }, DispatcherPriority.Render);
    }

    /// <summary>Plays <paramref name="exit"/> backwards from rest (to its start state), then calls <paramref name="done"/>.</summary>
    public static void Leave(Visual visual, Entrance exit, Action? done = null)
    {
        ArgumentNullException.ThrowIfNull(visual);
        ArgumentNullException.ThrowIfNull(exit);
        if (Instant)
        {
            visual.Opacity = exit.Opacity;
            done?.Invoke();
            return;
        }

        var reduced = Motion.Reduced;
        var fade = reduced ? ReducedFade : exit.Fade;
        visual.RenderTransformOrigin = exit.Origin ?? RelativePoint.Center;
        var transitions = Others(visual);
        transitions.Add(new DoubleTransition { Property = Visual.OpacityProperty, Duration = fade, Easing = FadeEasing });
        if (!reduced && exit.Moves)
        {
            transitions.Add(new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = fade, Easing = FadeEasing });
        }

        visual.Transitions = transitions;
        visual.Opacity = exit.Opacity;
        if (!reduced && exit.Moves)
        {
            visual.RenderTransform = TransformOperations.Parse(exit.StartTransform);
        }

        if (done is not null)
        {
            DispatcherTimer.RunOnce(done, fade);
        }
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
