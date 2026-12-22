using Avalonia.Animation.Easings;

namespace Vintner.Animation;

/// <summary>A curve that knows how long it takes to come to rest; give the animation that <see cref="Duration"/>.</summary>
public abstract class SettlingCurve : Easing
{
    public abstract TimeSpan Duration { get; }
}
