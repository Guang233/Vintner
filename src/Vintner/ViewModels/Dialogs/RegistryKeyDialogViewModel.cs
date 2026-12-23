using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Saves;
using Vintner.Services.Shell;

namespace Vintner.ViewModels.Dialogs;

/// <summary>Adds a registry key as a save location: one of the prefix's, or typed (docs/modules/10-saves.md §3).</summary>
public sealed partial class RegistryKeyDialogViewModel(IDialog dialog, IReadOnlyList<string> keys, Func<string, Task> add) : ViewModelBase
{
    public IReadOnlyList<string> Keys { get; } = keys;

    public bool HasKeys => Keys.Count > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    [NotifyPropertyChangedFor(nameof(IsRefused))]
    public partial string Key { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? SelectedKey { get; set; }

    /// <summary>Says why it cannot be added, instead of only a disabled button.</summary>
    public bool IsRefused => !string.IsNullOrWhiteSpace(Key) && !CanAdd();

    partial void OnSelectedKeyChanged(string? value)
    {
        if (value is not null)
        {
            Key = SaveRegistry.Hive + value;
        }
    }

    private bool CanAdd() => SaveRegistry.Normalize(Key) is not null;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task Add()
    {
        dialog.Dismiss();
        await add(Key);
    }

    [RelayCommand]
    private void Cancel() => dialog.Dismiss();
}
