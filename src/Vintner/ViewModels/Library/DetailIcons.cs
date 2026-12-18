using Avalonia.Data.Converters;
using Material.Icons;
using Vintner.Localization;

namespace Vintner.ViewModels.Library;

/// <summary>Values of the detail page that depend on state.</summary>
public static class DetailIcons
{
    /// <summary>A filled heart for favorites, an outline otherwise.</summary>
    public static readonly IValueConverter Favorite =
        new FuncValueConverter<bool, MaterialIconKind>(favorite => favorite ? MaterialIconKind.Heart : MaterialIconKind.HeartOutline);

    /// <summary>A collapsed description shows four lines; 0 means no limit.</summary>
    public static readonly IValueConverter DescriptionLines = new FuncValueConverter<bool, int>(expanded => expanded ? 0 : 4);

    public static readonly IValueConverter ExpandText =
        new FuncValueConverter<bool, string>(expanded => Localizer.Instance[expanded ? "Detail.ShowLess" : "Detail.ShowMore"]);
}
