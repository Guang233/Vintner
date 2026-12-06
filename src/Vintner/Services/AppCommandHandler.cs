using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Platform;
using Vintner.ViewModels.Library;

namespace Vintner.Services;

/// <summary>Runs command-line requests (docs/modules/01-library.md §5.1) on the UI thread.</summary>
public sealed class AppCommandHandler(LibraryService library, GameActions actions, UiShell shell)
{
    public Task HandleAsync(AppCommand command) =>
        Dispatcher.UIThread.InvokeAsync(() => RunAsync(command));

    private async Task RunAsync(AppCommand command)
    {
        if (!command.Minimized)
        {
            Activate();
        }

        if (command.Kind == AppCommandKind.Show || command.Game is not { } reference)
        {
            return;
        }

        var game = AppCommand.FindGame(await library.GetAllAsync(), reference);
        if (game is null)
        {
            shell.Error(LocalizableText.Of("CommandLine.GameNotFound", ("game", reference)));
            return;
        }

        if (command.Kind == AppCommandKind.Open)
        {
            actions.ShowDetails(game.Id);
        }
        else
        {
            await actions.LaunchAsync(game.Id, null);
        }
    }

    private static void Activate()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
        {
            if (window.WindowState == WindowState.Minimized)
            {
                window.WindowState = WindowState.Normal;
            }

            window.Show();
            window.Activate();
        }
    }
}
