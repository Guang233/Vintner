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

    /// <summary>The command line Vintner was started with.</summary>
    internal static Core.Platform.AppCommand StartupCommand { get; set; } = new(Core.Platform.AppCommandKind.Show);

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (Services is not null && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Services.GetRequiredService<AppearanceService>().Initialize();
            var window = new MainWindow
            {
                DataContext = Services.GetRequiredService<MainWindowViewModel>(),
            };
            desktop.MainWindow = window;
            var command = StartupCommand;
            if (command.Minimized)
            {
                window.WindowState = Avalonia.Controls.WindowState.Minimized;
            }

            if (command.Kind != Core.Platform.AppCommandKind.Show)
            {
                var services = Services;
                window.Opened += (_, _) => _ = services.GetRequiredService<AppCommandHandler>().HandleAsync(command);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
