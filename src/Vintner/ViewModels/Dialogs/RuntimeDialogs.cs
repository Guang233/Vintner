using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Runners;
using Vintner.Localization;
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
    bool isDanger = true,
    string? cancelText = null) : ViewModelBase
{
    public string Heading { get; } = heading;

    public string Message { get; } = message;

    public string CancelText { get; } = cancelText ?? Localizer.Instance["Common.Cancel"];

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

/// <summary>One superseded download in <see cref="CleanUpDialogViewModel"/>.</summary>
public sealed partial class OldBuildViewModel(OldBuild build, long size) : ObservableObject
{
    public OldBuild Build { get; } = build;

    public long Bytes { get; } = size;

    public string Name => Build.Name;

    public string Size => Format.Size(Bytes);

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = true;
}

/// <summary>Chooses which superseded downloads to delete (docs/modules/02-runners.md §5.2).</summary>
public sealed partial class CleanUpDialogViewModel : ViewModelBase
{
    private readonly IDialog _dialog;
    private readonly Func<IReadOnlyList<OldBuild>, Task> _delete;

    public CleanUpDialogViewModel(IDialog dialog, IEnumerable<(OldBuild Build, long Size)> builds, Func<IReadOnlyList<OldBuild>, Task> delete)
    {
        _dialog = dialog;
        _delete = delete;
        Builds = [.. builds.Select(b => new OldBuildViewModel(b.Build, b.Size))];
        foreach (var build in Builds)
        {
            build.PropertyChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(Total));
                DeleteCommand.NotifyCanExecuteChanged();
            };
        }
    }

    public IReadOnlyList<OldBuildViewModel> Builds { get; }

    public string Total => Format.Text("Runtime.CleanUp.Total", ("size", Format.Size(Builds.Where(b => b.IsSelected).Sum(b => b.Bytes))));

    private bool CanDelete() => Builds.Any(b => b.IsSelected);

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task Delete()
    {
        _dialog.Dismiss();
        await _delete([.. Builds.Where(b => b.IsSelected).Select(b => b.Build)]);
    }

    [RelayCommand]
    private void Cancel() => _dialog.Dismiss();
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
