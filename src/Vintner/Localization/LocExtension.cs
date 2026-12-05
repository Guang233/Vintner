using Avalonia;
using Avalonia.Markup.Xaml;

namespace Vintner.Localization;

/// <summary>
/// XAML markup extension for localized text that updates when the language changes:
/// <c>Text="{loc:Loc Library.Empty.Title}"</c>.
/// </summary>
public sealed class LocExtension : MarkupExtension
{
    public LocExtension()
    {
    }

    public LocExtension(string key)
    {
        Key = key;
    }

    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        Localizer.Instance.Observe(Key).ToBinding();
}
