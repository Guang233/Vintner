using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Vintner.Core.Settings;
using Vintner.ViewModels;

namespace Vintner.Views.Pages;

public partial class SettingsPageView : UserControl
{
    /// <summary>True when the selected category's id equals the parameter.</summary>
    public static readonly IValueConverter IsCategory =
        new FuncValueConverter<OptionItem?, string?, bool>((category, id) => category?.Value is string value && value == id);

    /// <summary>The swatch of an accent choice; the named colors match the ones the theme applies.</summary>
    public static readonly IValueConverter Swatch = new FuncValueConverter<object?, IBrush?>(value => value switch
    {
        AccentMode.Brand => new SolidColorBrush(Color.Parse("#8E2C48")),
        AccentMode.Blue => new SolidColorBrush(Color.Parse("#0A59F7")),
        AccentMode.Green => new SolidColorBrush(Color.Parse("#537834")),
        AccentMode.Red => new SolidColorBrush(Color.Parse("#D03A2F")),
        AccentMode.Orange => new SolidColorBrush(Color.Parse("#D48806")),

        // The system's own color is not known here: a blend stands for "whatever the system uses".
        AccentMode.System => new LinearGradientBrush
        {
            StartPoint = new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Relative),
            EndPoint = new Avalonia.RelativePoint(1, 1, Avalonia.RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.Parse("#E0607E"), 0),
                new GradientStop(Color.Parse("#7A6FF0"), 0.5),
                new GradientStop(Color.Parse("#3CB4A0"), 1),
            },
        },
        _ => null,
    });

    /// <summary>The custom choice shows a palette glyph instead of a color.</summary>
    public static readonly IValueConverter IsCustom = new FuncValueConverter<object?, bool>(value => value is AccentMode.Custom);

    public SettingsPageView()
    {
        InitializeComponent();
    }
}
