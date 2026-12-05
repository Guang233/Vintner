using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Vintner.ViewModels;
using Vintner.ViewModels.Pages;
using Vintner.Views.Pages;

namespace Vintner;

/// <summary>
/// Maps page view models to views. Explicit (no reflection) so it is trim-safe.
/// </summary>
public sealed class ViewLocator : IDataTemplate
{
    private static readonly Dictionary<Type, Func<Control>> Views = new()
    {
        [typeof(LibraryPageViewModel)] = () => new LibraryPageView(),
        [typeof(StatsPageViewModel)] = () => new StatsPageView(),
        [typeof(SteamPageViewModel)] = () => new SteamPageView(),
        [typeof(RuntimePageViewModel)] = () => new RuntimePageView(),
        [typeof(SettingsPageViewModel)] = () => new SettingsPageView(),
    };

    public Control? Build(object? param) =>
        param is not null && Views.TryGetValue(param.GetType(), out var factory)
            ? factory()
            : new TextBlock { Text = "View not found: " + param?.GetType().FullName };

    public bool Match(object? data) => data is ViewModelBase && Views.ContainsKey(data.GetType());
}
