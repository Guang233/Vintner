using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Services;
using Vintner.ViewModels;
using Vintner.Views;

namespace Vintner;

public partial class App : Application
{
    /// <summary>
    /// Root service provider, set by <see cref="Program"/> before Avalonia starts.
    /// Null when running inside the XAML previewer.
    /// </summary>
    internal static IServiceProvider? Services { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (Services is not null && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Services.GetRequiredService<AppearanceService>().Initialize();
            desktop.MainWindow = new MainWindow
            {
                DataContext = Services.GetRequiredService<MainWindowViewModel>(),
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
