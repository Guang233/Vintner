namespace Vintner.Animation;

/// <summary>
/// The "reduce motion" preference (docs/06-ui-design.md §6). Controls that run their own
/// animations read it; AppearanceService keeps it in sync with the setting.
/// </summary>
public static class Motion
{
    /// <summary>When true, springs are replaced by short fades and nothing stretches, bounces or pulses.</summary>
    public static bool Reduced { get; set; }
}
