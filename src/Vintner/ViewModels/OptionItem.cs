using Vintner.Localization;

namespace Vintner.ViewModels;

/// <summary>
/// A selectable option whose label is either localized (<paramref name="labelKey"/>)
/// or fixed (e.g. language names, which are always shown in their own language).
/// </summary>
public sealed class OptionItem(object value, string? labelKey, string? fixedLabel = null) : ViewModelBase
{
    public object Value { get; } = value;

    public string Label => fixedLabel ?? Localizer.Instance[labelKey ?? string.Empty];

    public void RefreshLabel() => OnPropertyChanged(nameof(Label));

    public static OptionItem Localized(object value, string labelKey) => new(value, labelKey);

    public static OptionItem Fixed(object value, string label) => new(value, null, label);
}
