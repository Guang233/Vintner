using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Vintner.Controls;

/// <summary>
/// Names for screen readers (NFR-A11Y-01). Most controls are named by a text that is on screen
/// already: a button by the text or tooltip it has, a field by the label in front of it. This
/// connects the two for every control, so views only set <see cref="AutomationProperties.NameProperty"/>
/// where there is no such text. The connection is to the text block itself and follows it when the
/// language or the content changes.
/// </summary>
public static class AutomationNames
{
    private static bool _registered;

    /// <summary>Hooks every control in the app; called once at startup.</summary>
    public static void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;
        Control.LoadedEvent.AddClassHandler<Button>((c, _) => NameByContent(c));
        Control.LoadedEvent.AddClassHandler<ListBoxItem>((c, _) => NameByContent(c));
        Control.LoadedEvent.AddClassHandler<TabItem>((c, _) => NameByContent(c));
        Control.LoadedEvent.AddClassHandler<TextBox>((c, _) => NameByLabel(c));
        Control.LoadedEvent.AddClassHandler<ComboBox>((c, _) => NameByLabel(c));
        Control.LoadedEvent.AddClassHandler<RangeBase>((c, _) => NameByLabel(c));
    }

    /// <summary>Whether a view or an earlier call has taken care of it.</summary>
    private static bool IsNamed(Control control) =>
        AutomationProperties.GetLabeledBy(control) is not null || control.IsSet(AutomationProperties.NameProperty);

    private static void NameByContent(Control control)
    {
        if (IsNamed(control))
        {
            return;
        }

        if (control is ToggleSwitch)
        {
            NameByLabel(control);
        }
        else if (FirstText(control) is { } text)
        {
            AutomationProperties.SetLabeledBy(control, text);
        }
        else if (control.IsSet(ToolTip.TipProperty))
        {
            control.Bind(AutomationProperties.NameProperty, control.GetObservable(ToolTip.TipProperty, tip => tip as string));
        }
    }

    private static void NameByLabel(Control control)
    {
        // Parts of other controls (the field in an editable combo box, scroll bars) are not on their own.
        if (IsNamed(control) || control.TemplatedParent is not null)
        {
            return;
        }

        if (LabelOf(control) is { } label)
        {
            AutomationProperties.SetLabeledBy(control, label);
        }
        else if (control is TextBox box)
        {
            box.Bind(AutomationProperties.NameProperty, box.GetObservable(TextBox.PlaceholderTextProperty));
        }
        else if (control.IsSet(ToolTip.TipProperty))
        {
            control.Bind(AutomationProperties.NameProperty, control.GetObservable(ToolTip.TipProperty, tip => tip as string));
        }
    }

    /// <summary>The closest text before the control within the same view: beside it, above it, or the heading of its group.</summary>
    private static TextBlock? LabelOf(Control control)
    {
        Visual child = control;
        foreach (var ancestor in control.GetVisualAncestors())
        {
            if (ancestor is Panel panel)
            {
                for (var i = panel.Children.IndexOf((Control)child) - 1; i >= 0; i--)
                {
                    if (IsControl(panel.Children[i]))
                    {
                        continue;
                    }

                    if (FirstText(panel.Children[i]) is { } text)
                    {
                        return text;
                    }
                }
            }

            if (ancestor is UserControl or ListBoxItem or TopLevel)
            {
                return null;
            }

            child = ancestor;
        }

        return null;
    }

    private static bool IsControl(Visual visual) => visual is Button or TextBox or ComboBox or RangeBase or ItemsControl;

    /// <summary>The first text in a subtree that is not part of another control.</summary>
    private static TextBlock? FirstText(Visual root)
    {
        if (root is TextBlock { Text.Length: > 0 } text)
        {
            return text;
        }

        foreach (var child in root.GetVisualChildren())
        {
            if (!IsControl(child) && child.IsVisible && FirstText(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
