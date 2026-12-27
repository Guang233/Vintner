using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Diagnostics;
using Vintner.Core.Launching;
using Vintner.Localization;

namespace Vintner.ViewModels.Runtime;

/// <summary>Where the edited options are used: which options apply.</summary>
public sealed record LaunchOptionTarget(bool WindowsGame, bool Proton)
{
    /// <summary>The Proton build's name, for the options it ignores.</summary>
    public string? Runner { get; init; }

    public IReadOnlySet<string> Ignored { get; init; } = new HashSet<string>();

    public static LaunchOptionTarget Native { get; } = new(false, false);

    public bool Applies(LaunchOption option)
    {
        ArgumentNullException.ThrowIfNull(option);
        return option.Scope switch
        {
            LaunchOptionScope.Proton => Proton,
            LaunchOptionScope.Wine => WindowsGame,
            _ => true,
        };
    }
}

/// <summary>
/// The graphical launch options: switches and fields that write a Steam-style launch options line,
/// and the line itself, which can be edited directly. Both directions stay in sync; parts of the
/// line the editor does not know are kept as typed.
/// </summary>
public sealed partial class LaunchOptionsEditorViewModel : ViewModelBase
{
    private readonly IReadOnlyList<string> _gpuVendors;
    private LaunchOptionsLine _line = new();
    private LaunchOptionTarget _target = LaunchOptionTarget.Native;
    private bool _syncing;

    /// <param name="programExists">Whether a program is installed (wrappers show a hint otherwise).</param>
    /// <param name="gpuVendors">PCI vendor ids of the GPUs; null reads them from the system.</param>
    /// <param name="screen">The size of the screen in pixels; null when it is not known.</param>
    public LaunchOptionsEditorViewModel(
        Func<string, bool> programExists,
        IReadOnlyList<string>? gpuVendors = null,
        Func<(int Width, int Height)?>? screen = null)
    {
        ArgumentNullException.ThrowIfNull(programExists);
        _gpuVendors = gpuVendors ?? GraphicsInfo.Vendors;
        foreach (var group in Enum.GetValues<LaunchOptionGroup>())
        {
            var items = LaunchOptionCatalog.All.Prepend(LaunchOptionCatalog.Upscale(screen ?? (() => null))).Where(o => o.Group == group)
                .Select(o => new LaunchOptionItemViewModel(o, OnItemChanged, o.Program is { } program && !programExists(program)))
                .ToList();
            Groups.Add(new LaunchOptionGroupViewModel(group, items));
        }

        Refresh();
    }

    public ObservableCollection<LaunchOptionGroupViewModel> Groups { get; } = [];

    /// <summary>Shows every option instead of the common ones and those in use.</summary>
    [ObservableProperty]
    public partial bool ShowAll { get; set; }

    /// <summary>Finds options by title, description or what they write.</summary>
    [ObservableProperty]
    public partial string? SearchText { get; set; }

    /// <summary>The search has no results.</summary>
    [ObservableProperty]
    public partial bool NothingFound { get; set; }

    partial void OnShowAllChanged(bool value) => Refresh();

    partial void OnSearchTextChanged(string? value) => Refresh();

    // ---- DLL overrides (WINEDLLOVERRIDES in the line) ----
    public ObservableCollection<DllOverrideRow> Dlls { get; } = [];

    /// <summary>Only Wine and Proton know them.</summary>
    [ObservableProperty]
    public partial bool HasDlls { get; set; }

    /// <summary>Which DLLs of the game Vintner already prefers on its own; null when none.</summary>
    [ObservableProperty]
    public partial string? AutomaticDlls { get; set; }

    [RelayCommand]
    private void AddDll() => Dlls.Add(NewRow(null));

    private DllOverrideRow NewRow(DllOverride? entry) => new(entry, OnDllsChanged, row =>
    {
        Dlls.Remove(row);
        OnDllsChanged();
    });

    private List<DllOverride> TypedDlls() => [.. DllOverrides.Parse(DllOverrides.Format(Dlls.Select(d => d.Entry).OfType<DllOverride>()))];

    private void OnDllsChanged() => Write(() => _line.SetEnvironment(GameDlls.Variable, DllOverrides.Format(TypedDlls())));

    /// <summary>Shows the overrides of the line; rows being typed stay while they say the same.</summary>
    private void ShowDlls()
    {
        var entries = DllOverrides.Parse(_line.GetEnvironment(GameDlls.Variable));
        HasDlls = _target.WindowsGame || entries.Count > 0;
        if (entries.SequenceEqual(TypedDlls()))
        {
            return;
        }

        Dlls.Clear();
        foreach (var entry in entries)
        {
            Dlls.Add(NewRow(entry));
        }
    }

    /// <summary>The launch options line (a <see cref="LaunchSettings.CommandTemplate"/>).</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? Error { get; set; }

    public bool IsValid => Error is null;

    public LaunchOptionItemViewModel Item(string id) => Groups.SelectMany(g => g.Items).Single(i => i.Option.Id == id);

    public void SetTarget(LaunchOptionTarget target)
    {
        _target = target;
        Refresh();
    }

    /// <summary>Shows <paramref name="text"/> (stored settings), replacing what was typed.</summary>
    public void Load(string? text) => Text = text ?? string.Empty;

    /// <summary>Shows a line built from <paramref name="line"/> (used to fold old separate settings into the line).</summary>
    public void Load(LaunchOptionsLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        _line = line;
        Error = null;
        _syncing = true;
        try
        {
            Text = line.ToString();
        }
        finally
        {
            _syncing = false;
        }

        Refresh();
    }

    partial void OnTextChanged(string value)
    {
        if (_syncing)
        {
            return;
        }

        try
        {
            _line = LaunchOptionsLine.Parse(value);
            Error = null;
        }
        catch (FormatException ex)
        {
            Error = Format.Text("Runtime.LaunchOptions.Invalid", ("detail", ex.Message));
            return;
        }

        Refresh();
    }

    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(IsValid));

    private void OnItemChanged(LaunchOptionItemViewModel item) => Write(() =>
    {
        // Found by searching while gamescope is off.
        if (item.Option.NeedsGamescope && item.Value is not null)
        {
            _line.Gamescope = true;
        }

        item.Option.Write(_line, item.Value);
    });

    private void Write(Action change)
    {
        if (_syncing || !IsValid)
        {
            return;
        }

        change();
        _syncing = true;
        try
        {
            Text = _line.ToString();
        }
        finally
        {
            _syncing = false;
        }

        Refresh();
    }

    /// <summary>Shows the values of the line in the items, and which items are visible.</summary>
    private void Refresh()
    {
        var hybrid = _gpuVendors.Count > 1;
        var nvidia = _gpuVendors.Contains("10de", StringComparer.OrdinalIgnoreCase);
        var words = (SearchText ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var searching = words.Length > 0;
        foreach (var group in Groups)
        {
            foreach (var item in group.Items)
            {
                var option = item.Option;
                var value = option.Read(_line);
                item.Show(value);
                var hardware = option.Hardware switch
                {
                    LaunchOptionHardware.Nvidia => nvidia,
                    LaunchOptionHardware.HybridNvidia => hybrid && nvidia,
                    LaunchOptionHardware.HybridMesa => hybrid && !nvidia,
                    _ => true,
                };
                item.Unsupported = _target.Proton && _target.Ignored.Contains(option.Id)
                    ? Format.Text("Runtime.LaunchOptions.Unsupported", ("runner", _target.Runner))
                    : null;

                // What is in the line can always be seen and switched off.
                var useful = value is not null || (_target.Applies(option) && hardware);
                item.IsVisible = searching
                    ? useful && item.Matches(words)
                    : useful && (!option.NeedsGamescope || _line.Gamescope)
                        && (ShowAll || value is not null || (option.Common && item.Unsupported is null));
            }

            group.IsVisible = group.Items.Any(i => i.IsVisible);
        }

        NothingFound = searching && Groups.All(g => !g.IsVisible);

        ShowDlls();
    }
}

public sealed partial class LaunchOptionGroupViewModel(LaunchOptionGroup group, IReadOnlyList<LaunchOptionItemViewModel> items) : ViewModelBase
{
    public string Title => Localizer.Instance["LaunchOption.Group." + group];

    public IReadOnlyList<LaunchOptionItemViewModel> Items { get; } = items;

    [ObservableProperty]
    public partial bool IsVisible { get; set; }
}

/// <summary>One option: a switch, a list of choices, a number or a size.</summary>
public sealed partial class LaunchOptionItemViewModel : ViewModelBase
{
    private readonly Action<LaunchOptionItemViewModel> _changed;
    private bool _showing;

    public LaunchOptionItemViewModel(LaunchOption option, Action<LaunchOptionItemViewModel> changed, bool programMissing)
    {
        Option = option;
        _changed = changed;
        MissingProgram = programMissing && option.Program is { } program ? Format.Text("Runtime.Wrapper.Missing", ("program", program)) : null;
        _showing = true;
        ChoiceOptions = [OptionItem.Localized(string.Empty, option.NamedChoices ? $"LaunchOption.{option.Id}.Off" : "LaunchOption.Default"),
            .. option.Choices.Select(c => option.NamedChoices ? OptionItem.Localized(c, $"LaunchOption.{option.Id}.{c}") : OptionItem.Fixed(c, c))];
        SelectedChoice = ChoiceOptions[0];
        _showing = false;
    }

    public LaunchOption Option { get; }

    public string Title => Localizer.Instance["LaunchOption." + Option.Id];

    public string Hint => Localizer.Instance[$"LaunchOption.{Option.Id}.Hint"];

    public string Syntax => Option.Syntax;

    public string Example => Option.Example;

    public string? MissingProgram { get; }

    /// <summary>Whether every word is found in what the option says or writes.</summary>
    internal bool Matches(IEnumerable<string> words) =>
        words.All(w => Title.Contains(w, StringComparison.CurrentCultureIgnoreCase)
            || Hint.Contains(w, StringComparison.CurrentCultureIgnoreCase)
            || Syntax.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>Why the option does nothing with the selected Proton build.</summary>
    [ObservableProperty]
    public partial string? Unsupported { get; set; }

    /// <summary>A gamescope setting, shown under the gamescope switch.</summary>
    public bool IsNested => Option.NeedsGamescope;

    public bool IsSwitch => Option.Kind == LaunchOptionKind.Switch;

    public bool IsChoice => Option.Kind == LaunchOptionKind.Choice;

    public bool IsNumber => Option.Kind == LaunchOptionKind.Number;

    public bool IsSize => Option.Kind == LaunchOptionKind.Size;

    [ObservableProperty]
    public partial bool IsVisible { get; set; }

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    [ObservableProperty]
    public partial List<OptionItem> ChoiceOptions { get; set; }

    [ObservableProperty]
    public partial OptionItem? SelectedChoice { get; set; }

    [ObservableProperty]
    public partial string? NumberText { get; set; }

    [ObservableProperty]
    public partial string? WidthText { get; set; }

    [ObservableProperty]
    public partial string? HeightText { get; set; }

    /// <summary>The value to write: null removes the option.</summary>
    public string? Value => Option.Kind switch
    {
        LaunchOptionKind.Switch => IsOn ? LaunchOption.On : null,
        LaunchOptionKind.Choice => SelectedChoice?.Value is string { Length: > 0 } choice ? choice : null,
        LaunchOptionKind.Number => Option.IsNumber(NumberText) ? NumberText!.Trim() : null,
        _ => Size(),
    };

    /// <summary>Shows <paramref name="value"/> read from the line, without writing it back.</summary>
    internal void Show(string? value)
    {
        _showing = true;
        try
        {
            switch (Option.Kind)
            {
                case LaunchOptionKind.Switch:
                    IsOn = value is not null;
                    break;
                case LaunchOptionKind.Choice:
                    var choice = ChoiceOptions.FirstOrDefault(c => (string)c.Value == (value ?? string.Empty));
                    if (choice is null)
                    {
                        // A value typed into the line that the list does not have stays selectable.
                        choice = OptionItem.Fixed(value!, value!);
                        ChoiceOptions = [.. ChoiceOptions.Where(c => Option.Choices.Contains((string)c.Value) || (string)c.Value == string.Empty), choice];
                    }

                    SelectedChoice = choice;
                    break;
                case LaunchOptionKind.Number:
                    // An invalid number being typed is kept in the field.
                    if (value is not null || Option.IsNumber(NumberText))
                    {
                        NumberText = value;
                    }

                    break;
                default:
                    var (width, height) = LaunchOptionCatalog.SplitSize(value);
                    if (value is not null || Size() is not null)
                    {
                        WidthText = width;
                        HeightText = height;
                    }

                    break;
            }
        }
        finally
        {
            _showing = false;
        }
    }

    partial void OnIsOnChanged(bool value) => Notify();

    partial void OnSelectedChoiceChanged(OptionItem? value) => Notify();

    partial void OnNumberTextChanged(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || Option.IsNumber(value))
        {
            Notify();
        }
    }

    partial void OnWidthTextChanged(string? value) => NotifySize();

    partial void OnHeightTextChanged(string? value) => NotifySize();

    private void NotifySize()
    {
        bool Valid(string? s) => string.IsNullOrWhiteSpace(s) || LaunchOptionCatalog.IsNumber(s);
        if (Valid(WidthText) && Valid(HeightText))
        {
            Notify();
        }
    }

    private string? Size()
    {
        var width = LaunchOptionCatalog.IsNumber(WidthText) ? WidthText!.Trim() : string.Empty;
        var height = LaunchOptionCatalog.IsNumber(HeightText) ? HeightText!.Trim() : string.Empty;
        return width.Length == 0 && height.Length == 0 ? null : $"{width}x{height}";
    }

    private void Notify()
    {
        if (!_showing)
        {
            _changed(this);
        }
    }
}
