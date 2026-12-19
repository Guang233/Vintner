using Avalonia;
using Avalonia.Controls;

namespace Vintner.Animation;

/// <summary>Which designed move <see cref="Reveal"/> plays (see <see cref="Moves"/>).</summary>
public enum RevealKind
{
    Page,
    Tab,
    Category,
    Step,
    Disclose,
    Roll,
}

/// <summary>What <see cref="Reveal.AppearProperty"/> plays when an element is shown (see <see cref="Moves"/>).</summary>
public enum AppearKind
{
    None,
    ActionBar,
    Badge,
    LaunchMorph,
    Heart,
    Disclose,
}

/// <summary>
/// Replays an entrance on an element whenever <see cref="KeyProperty"/> changes, e.g. the
/// selected tab of the content it holds. When the key is a number, a larger key comes from one
/// side and a smaller from the other, so content follows the control that switched it.
/// </summary>
public sealed class Reveal : AvaloniaObject
{
    public static readonly AttachedProperty<object?> KeyProperty =
        AvaloniaProperty.RegisterAttached<Reveal, Visual, object?>("Key");

    public static readonly AttachedProperty<RevealKind> KindProperty =
        AvaloniaProperty.RegisterAttached<Reveal, Visual, RevealKind>("Kind", RevealKind.Tab);

    /// <summary>Plays an entrance each time the element goes from hidden to shown (not when first loaded).</summary>
    public static readonly AttachedProperty<AppearKind> AppearProperty =
        AvaloniaProperty.RegisterAttached<Reveal, Visual, AppearKind>("Appear");

    static Reveal()
    {
        KeyProperty.Changed.AddClassHandler<Visual>(OnKeyChanged);
        Visual.IsVisibleProperty.Changed.AddClassHandler<Visual>(OnVisibleChanged);
    }

    public static AppearKind GetAppear(Visual visual) => visual.GetValue(AppearProperty);

    public static void SetAppear(Visual visual, AppearKind value) => visual.SetValue(AppearProperty, value);

    private static void OnVisibleChanged(Visual visual, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true || GetAppear(visual) is AppearKind.None || (visual as Control)?.IsLoaded != true)
        {
            return;
        }

        Choreo.Enter(visual, GetAppear(visual) switch
        {
            AppearKind.ActionBar => Moves.ActionBar,
            AppearKind.Badge => Moves.BadgePop,
            AppearKind.LaunchMorph => Moves.LaunchMorph,
            AppearKind.Heart => Moves.HeartPop,
            _ => Moves.Disclose,
        });
    }

    public static object? GetKey(Visual visual) => visual.GetValue(KeyProperty);

    public static void SetKey(Visual visual, object? value) => visual.SetValue(KeyProperty, value);

    public static RevealKind GetKind(Visual visual) => visual.GetValue(KindProperty);

    public static void SetKind(Visual visual, RevealKind value) => visual.SetValue(KindProperty, value);

    private static void OnKeyChanged(Visual visual, AvaloniaPropertyChangedEventArgs e)
    {
        // The first value is the initial state, not a switch; nothing to reveal off screen either.
        if (e.OldValue is null || !visual.IsEffectivelyVisible || (visual as Control)?.IsLoaded == false)
        {
            return;
        }

        var back = Compare(e.OldValue, e.NewValue) < 0;
        var move = GetKind(visual) switch
        {
            RevealKind.Page => back ? Moves.PageUp : Moves.PageDown,
            RevealKind.Category => back ? Moves.CategoryUp : Moves.CategoryDown,
            RevealKind.Step => back ? Moves.StepBack : Moves.StepForward,
            RevealKind.Disclose => Moves.Disclose,
            RevealKind.Roll => back ? Moves.RollDown : Moves.RollUp,
            _ => back ? Moves.TabBack : Moves.TabForward,
        };
        Choreo.Enter(visual, move);
    }

    /// <summary>Numbers (indexes) order the move; anything else always moves forward.</summary>
    internal static int Compare(object? oldValue, object? newValue) =>
        oldValue is IComparable a && newValue is not null && a.GetType() == newValue.GetType() ? Math.Sign(a.CompareTo(newValue)) * -1 : 1;
}
