using Avalonia;
using Material.Icons;

namespace Vintner.ViewModels.Pages;

/// <summary>An entry of the settings page's list of categories.</summary>
/// <param name="startsGroup">Stands a little apart from the entry above: related categories sit together.</param>
public sealed class SettingsCategory(string id, MaterialIconKind icon, string? labelKey, string? fixedLabel = null, bool startsGroup = false)
    : OptionItem(id, labelKey, fixedLabel)
{
    public MaterialIconKind Icon { get; } = icon;

    public Thickness Margin { get; } = new(0, startsGroup ? 8 : 0, 0, 0);
}
