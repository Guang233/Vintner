using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Launching;
using Vintner.Localization;

namespace Vintner.ViewModels.Runtime;

/// <summary>One DLL in the launch options editor and which version of it is loaded.</summary>
public sealed partial class DllOverrideRow : ViewModelBase
{
    private readonly Action? _changed;
    private readonly Action<DllOverrideRow> _remove;

    public DllOverrideRow(DllOverride? entry, Action changed, Action<DllOverrideRow> remove)
    {
        _remove = remove;
        Name = entry?.Name ?? string.Empty;
        SelectedMode = Modes.First(m => (DllOverrideMode)m.Value == (entry?.Mode ?? DllOverrideMode.NativeFirst));
        _changed = changed;
    }

    public IReadOnlyList<OptionItem> Modes { get; } =
        [.. Enum.GetValues<DllOverrideMode>().Select(m => OptionItem.Localized(m, $"DllOverride.{m}"))];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInvalid))]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial OptionItem? SelectedMode { get; set; }

    /// <summary>Something is typed that is no DLL name; it is not written to the line.</summary>
    public bool IsInvalid => !string.IsNullOrWhiteSpace(Name) && DllOverrides.Normalize(Name) is null;

    /// <summary>Null while no valid name is typed.</summary>
    public DllOverride? Entry => DllOverrides.Normalize(Name) is { } name && SelectedMode?.Value is DllOverrideMode mode ? new DllOverride(name, mode) : null;

    [RelayCommand]
    private void Remove() => _remove(this);

    partial void OnNameChanged(string value) => _changed?.Invoke();

    partial void OnSelectedModeChanged(OptionItem? value) => _changed?.Invoke();
}
