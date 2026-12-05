using Material.Icons;
using Vintner.Localization;

namespace Vintner.ViewModels;

/// <summary>A top-level page shown in the side menu.</summary>
public abstract class PageViewModel : ViewModelBase
{
    protected PageViewModel(string titleKey, MaterialIconKind icon)
    {
        TitleKey = titleKey;
        Icon = icon;
        Localizer.Instance.CultureChanged += (_, _) => OnPropertyChanged(nameof(Title));
    }

    public string TitleKey { get; }

    public MaterialIconKind Icon { get; }

    public string Title => Localizer.Instance[TitleKey];
}
