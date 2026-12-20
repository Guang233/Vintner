using CommunityToolkit.Mvvm.Input;
using Vintner.Services.Shell;

namespace Vintner.ViewModels.Dialogs;

/// <summary>
/// The first time the window is closed while it would stay in the tray: says so, and lets the
/// user decide what closing does from now on (docs/06-ui-design.md §4.11).
/// </summary>
public sealed partial class CloseChoiceDialogViewModel(IDialog dialog, Func<bool, Task> choose) : ViewModelBase
{
    /// <summary>Closing keeps Vintner in the tray, from now on.</summary>
    [RelayCommand]
    private async Task KeepInTray()
    {
        dialog.Dismiss();
        await choose(true);
    }

    /// <summary>Closing quits, from now on (and now).</summary>
    [RelayCommand]
    private async Task Quit()
    {
        dialog.Dismiss();
        await choose(false);
    }

    /// <summary>The window stays open; the question comes again next time.</summary>
    [RelayCommand]
    private void Cancel() => dialog.Dismiss();
}
