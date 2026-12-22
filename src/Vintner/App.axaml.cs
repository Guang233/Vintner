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

    /// <summary>The previous run ended abnormally (see <see cref="Bootstrap.CrashMarker"/>).</summary>
    internal static bool PreviousRunCrashed { get; set; }

    /// <summary>The crash report the previous run left, if it died from an exception.</summary>
    internal static string? PreviousCrashReport { get; set; }

    /// <summary>The command line Vintner was started with.</summary>
    internal static Core.Platform.AppCommand StartupCommand { get; set; } = new(Core.Platform.AppCommandKind.Show);

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Animation.PopupMotion.Register();
        Animation.ScrollIndicator.Register();
        Controls.SidewaysWheel.Register();
        Controls.AutomationNames.Register();

        var removed = Styles.OfType<SukiUI.SukiTheme>().Sum(Themes.SukiStyleFilter.Apply);
        Serilog.Log.Debug("Removed {Count} SukiUI styles of controls drawn by Vintner's themes", removed);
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
            var background = Services.GetRequiredService<BackgroundMode>();
            background.Attach(window);
            Services.GetRequiredService<TrayService>().Attach(this);

            // Started to the tray ("--minimized", e.g. when signing in): the window is not shown,
            // so it is not the main window yet either (the lifetime would show it); it becomes
            // that when it first opens (BackgroundMode.Show).
            var command = StartupCommand;
            var toTray = command.Minimized && Services.GetRequiredService<Core.Platform.ITrayHost>().IsAvailable;
            if (toTray)
            {
                Serilog.Log.Information("Started to the tray");
            }
            else
            {
                desktop.MainWindow = window;
            }

            // Last line of defence on the UI thread: log, tell the user, keep running.
            Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                Serilog.Log.Error(e.Exception, "Unhandled exception on the UI thread");
                Services.GetRequiredService<UiShell>().Error(e.Exception);
                e.Handled = true;
            };

            window.Opened += (_, _) => Serilog.Log.Information("Main window opened");
            if (PreviousRunCrashed)
            {
                var shell = Services.GetRequiredService<UiShell>();
                var report = PreviousCrashReport;
                window.Opened += (_, _) => shell.PreviousRunCrashed(report);
            }
            if (command.Minimized && !toTray)
            {
                window.WindowState = Avalonia.Controls.WindowState.Minimized;
            }

            if (command.Kind != Core.Platform.AppCommandKind.Show)
            {
                var services = Services;
                if (toTray)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = services.GetRequiredService<AppCommandHandler>().HandleAsync(command));
                }
                else
                {
                    window.Opened += (_, _) => _ = services.GetRequiredService<AppCommandHandler>().HandleAsync(command);
                }
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
