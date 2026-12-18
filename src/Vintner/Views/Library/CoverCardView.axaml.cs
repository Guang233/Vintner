using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace Vintner.Views.Library;

public partial class CoverCardView : UserControl
{
    /// <summary>Games that are not installed show their artwork at 45 % (Figma Status=Uninstalled).</summary>
    public static readonly IValueConverter InstalledOpacity = new FuncValueConverter<bool, double>(notInstalled => notInstalled ? 0.45 : 1);

    public CoverCardView()
    {
        InitializeComponent();
    }
}
