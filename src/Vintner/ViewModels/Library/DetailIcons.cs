using Avalonia.Data.Converters;
using Material.Icons;

namespace Vintner.ViewModels.Library;

/// <summary>Icons of the detail page that depend on state.</summary>
public static class DetailIcons
{
    /// <summary>A filled heart for favorites, an outline otherwise.</summary>
    public static readonly IValueConverter Favorite =
        new FuncValueConverter<bool, MaterialIconKind>(favorite => favorite ? MaterialIconKind.Heart : MaterialIconKind.HeartOutline);
}
