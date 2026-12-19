using Avalonia.Styling;

namespace Vintner.Themes;

/// <summary>
/// Removes the SukiUI styles of controls that Vintner draws with its own control themes.
/// </summary>
/// <remarks>
/// SukiUI styles some controls with plain styles (ListBox, CheckBox, ComboBox and others) instead
/// of control themes. Styles take precedence over any control theme, so Vintner's themes in
/// Themes/*.axaml would only apply partly while those styles exist. The rest of SukiUI (window,
/// side menu, toasts, dialogs) still needs its theme until those are replaced too.
/// </remarks>
internal static class SukiStyleFilter
{
    /// <summary>Controls whose look comes from Themes/*.axaml.</summary>
    internal static readonly IReadOnlySet<string> ReplacedControls = new HashSet<string>(StringComparer.Ordinal)
    {
        "ListBox", "ListBoxItem", "ComboBox", "ComboBoxItem", "CheckBox", "RadioButton", "ToolTip",
        "TabControl", "TabItem", "TabStrip", "TabStripItem", "ScrollViewer", "ScrollBar",
    };

    /// <summary>Removes styles whose selector starts at a replaced control; returns how many.</summary>
    public static int Apply(Styles theme)
    {
        var removed = 0;
        for (var i = theme.Count - 1; i >= 0; i--)
        {
            switch (theme[i])
            {
                case Style style when TargetsReplacedControl(style):
                    theme.RemoveAt(i);
                    removed++;
                    break;
                case Styles nested:
                    removed += Apply(nested);
                    break;
            }
        }

        return removed;
    }

    /// <summary>True when the selector's first element names a replaced control (for example "ListBoxItem:selected /template/ Border").</summary>
    internal static bool TargetsReplacedControl(Style style)
    {
        var selector = style.Selector?.ToString();
        if (string.IsNullOrEmpty(selector))
        {
            return false;
        }

        // A selector list ("CheckBox, RadioButton") is only removed when every part is replaced.
        return selector.Split(',').All(part => ReplacedControls.Contains(LeadingType(part.Trim())));
    }

    private static string LeadingType(string selector)
    {
        var end = 0;
        while (end < selector.Length && char.IsLetterOrDigit(selector[end]))
        {
            end++;
        }

        return selector[..end];
    }
}
