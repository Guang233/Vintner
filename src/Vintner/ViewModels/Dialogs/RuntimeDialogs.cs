using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Services.Shell;

namespace Vintner.ViewModels.Dialogs;

/// <summary>A yes/no question with an optional extra checkbox (e.g. "also delete files").</summary>
public sealed partial class ConfirmDialogViewModel(
    IDialog dialog,
    string heading,
    string message,
    string confirmText,
    Func<bool, Task> confirm,
    string? optionText = null,
    bool isDanger = true) : ViewModelBase
{
    public string Heading { get; } = heading;

    public string Message { get; } = message;

    public string ConfirmText { get; } = confirmText;

    public string? OptionText { get; } = optionText;

    public bool HasOption => OptionText is not null;

    public bool IsDanger { get; } = isDanger;

    [ObservableProperty]
    public partial bool OptionChecked { get; set; }

    [RelayCommand]
    private async Task Confirm()
    {
        dialog.Dismiss();
        await confirm(OptionChecked);
    }

    [RelayCommand]
    private void Cancel() => dialog.Dismiss();
}

/// <summary>Creates a shared prefix (docs/modules/03-prefix.md §10).</summary>
public sealed partial class CreatePrefixDialogViewModel(
    IDialog dialog,
    IReadOnlyList<OptionItem> runners,
    Func<string, string, Task> create) : ViewModelBase
{
    public IReadOnlyList<OptionItem> Runners { get; } = runners;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial OptionItem? SelectedRunner { get; set; } = runners.Count > 0 ? runners[0] : null;

    private bool CanConfirm() => !string.IsNullOrWhiteSpace(Name);

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private async Task Confirm()
    {
        dialog.Dismiss();
        await create(Name.Trim(), (string?)SelectedRunner?.Value ?? "default");
    }

    [RelayCommand]
    private void Cancel() => dialog.Dismiss();
}
