using Avalonia;
using Avalonia.Controls;

namespace Vintner.Controls;

/// <summary>
/// Width breakpoints for one control: <c>Responsive.Classes="Wide:1000 Wider:1300"</c> sets the
/// class <c>Wide</c> on the control while it is at least 1000 px wide, and <c>Wider</c> from
/// 1300 px, so styles can show more (or lay things out differently) as the window gets wider.
/// Breakpoints follow the control's own width, not the window's, so they hold wherever the
/// control is placed.
/// </summary>
public sealed class Responsive : AvaloniaObject
{
    public static readonly AttachedProperty<string?> ClassesProperty =
        AvaloniaProperty.RegisterAttached<Responsive, Control, string?>("Classes");

    static Responsive()
    {
        ClassesProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            control.SizeChanged -= OnSizeChanged;
            if (e.OldValue is string old)
            {
                foreach (var (name, _) in Parse(old))
                {
                    control.Classes.Remove(name);
                }
            }

            if (e.NewValue is string)
            {
                control.SizeChanged += OnSizeChanged;
                Update(control);
            }
        });
    }

    public static string? GetClasses(Control control) => control.GetValue(ClassesProperty);

    public static void SetClasses(Control control, string? value) => control.SetValue(ClassesProperty, value);

    /// <summary>"Wide:1000 Wider:1300" as (class, minimum width) pairs.</summary>
    internal static IEnumerable<(string Name, double MinWidth)> Parse(string spec)
    {
        foreach (var part in spec.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = part.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0 && double.TryParse(part[(colon + 1)..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var width))
            {
                yield return (part[..colon], width);
            }
        }
    }

    private static void OnSizeChanged(object? sender, SizeChangedEventArgs e) => Update((Control)sender!);

    private static void Update(Control control)
    {
        if (GetClasses(control) is not { } spec)
        {
            return;
        }

        foreach (var (name, minWidth) in Parse(spec))
        {
            control.Classes.Set(name, control.Bounds.Width >= minWidth);
        }
    }
}
