using Avalonia;

namespace Vintner.Animation;

/// <summary>
/// Turns entrances back on for one part of the tree while <see cref="Choreo.Instant"/> is set:
/// UI tests keep every screenshot instant and set <see cref="ForceProperty"/> only on the window
/// of a test that watches an entrance play.
/// </summary>
public sealed class MotionScope : AvaloniaObject
{
    public static readonly AttachedProperty<bool> ForceProperty =
        AvaloniaProperty.RegisterAttached<MotionScope, Visual, bool>("Force", inherits: true);

    public static bool GetForce(Visual visual) => visual.GetValue(ForceProperty);

    public static void SetForce(Visual visual, bool value) => visual.SetValue(ForceProperty, value);
}
