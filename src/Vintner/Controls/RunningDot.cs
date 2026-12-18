using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Vintner.Animation;

namespace Vintner.Controls;

/// <summary>
/// Figma "Running Dot": a green dot with a slow pulse (1.6 s), shown on running games. With
/// reduced motion the pulse is off and only the dot remains.
/// </summary>
public sealed class RunningDot : TemplatedControl
{
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        Classes.Set("Still", Motion.Reduced);
    }
}
