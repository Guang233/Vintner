using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Prefixes;
using Vintner.Localization;
using Vintner.Services.Shell;
using Vintner.ViewModels.Runtime;

namespace Vintner.ViewModels.Dialogs;

/// <summary>
/// Creates or edits a template of the user's (docs/modules/03-prefix.md §4.1): name, locale, font
/// replacement, winetricks verbs and environment variables, one <c>NAME=value</c> per line.
/// </summary>
public sealed partial class TemplateEditorDialogViewModel : ViewModelBase
{
    private const string OtherLocale = "\u0000other";
    private readonly IDialog _dialog;
    private readonly PrefixTemplate _original;
    private readonly Func<PrefixTemplate, Task> _save;

    public TemplateEditorDialogViewModel(IDialog dialog, PrefixTemplate template, Func<PrefixTemplate, Task> save)
    {
        ArgumentNullException.ThrowIfNull(template);
        _dialog = dialog;
        _original = template;
        _save = save;
        Heading = Localizer.Instance[template.Id.Length == 0 ? "Template.Editor.New" : "Template.Editor.Edit"];
        LocaleOptions =
        [
            OptionItem.Localized(string.Empty, "Runtime.Locale.None"),
            .. TemplateText.CommonLocales.Select(l => OptionItem.Fixed(l, l)),
            OptionItem.Localized(OtherLocale, "Template.Editor.OtherLocale"),
        ];
        FontOptions = Enum.GetValues<FontReplacementSet>().Select(f => OptionItem.Localized(f, "Template.Fonts." + f)).ToList();

        Name = template.Name ?? string.Empty;
        var locale = template.Locale ?? string.Empty;
        SelectedLocale = LocaleOptions.FirstOrDefault(o => (string)o.Value == locale) ?? LocaleOptions[^1];
        CustomLocale = SelectedLocale.Value as string == OtherLocale ? locale : string.Empty;
        SelectedFonts = FontOptions.First(o => (FontReplacementSet)o.Value == template.Fonts);
        VerbsText = string.Join(' ', template.Verbs);
        EnvironmentText = string.Join('\n', (template.Environment ?? new Dictionary<string, string>()).Select(e => $"{e.Key}={e.Value}"));
        Validate();
    }

    public string Heading { get; }

    public IReadOnlyList<OptionItem> LocaleOptions { get; }

    public IReadOnlyList<OptionItem> FontOptions { get; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomLocale))]
    public partial OptionItem SelectedLocale { get; set; } = null!;

    public bool IsCustomLocale => SelectedLocale.Value as string == OtherLocale;

    [ObservableProperty]
    public partial string CustomLocale { get; set; } = string.Empty;

    [ObservableProperty]
    public partial OptionItem SelectedFonts { get; set; } = null!;

    [ObservableProperty]
    public partial string VerbsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EnvironmentText { get; set; } = string.Empty;

    /// <summary>What has to change before it can be saved, empty when nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Problem { get; set; } = string.Empty;

    public bool HasProblem => Problem.Length > 0;

    partial void OnNameChanged(string value) => Validate();

    partial void OnSelectedLocaleChanged(OptionItem value) => Validate();

    partial void OnCustomLocaleChanged(string value) => Validate();

    partial void OnVerbsTextChanged(string value) => Validate();

    partial void OnEnvironmentTextChanged(string value) => Validate();

    /// <summary>The template as edited, or null while a line of the environment cannot be read.</summary>
    public PrefixTemplate? Build()
    {
        if (ParseEnvironment(EnvironmentText) is not { } environment)
        {
            return null;
        }

        var locale = IsCustomLocale ? CustomLocale.Trim() : (string)SelectedLocale.Value;
        return _original with
        {
            Name = Name.Trim(),
            Locale = locale.Length == 0 ? null : locale,
            Fonts = (FontReplacementSet)SelectedFonts.Value,
            Verbs = VerbsText.Split((char[])[' ', '\t', '\n', ','], StringSplitOptions.RemoveEmptyEntries),
            Environment = environment.Count > 0 ? environment : null,
        };
    }

    /// <summary>
    /// <c>NAME=value</c> lines; blank lines and <c>#</c> comments are skipped. Null when a line has no
    /// <c>=</c>. A value may be empty.
    /// </summary>
    internal static Dictionary<string, string>? ParseEnvironment(string text)
    {
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                return null;
            }

            variables[line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }

        return variables;
    }

    private void Validate()
    {
        if (SelectedLocale is null || SelectedFonts is null)
        {
            return;
        }

        if (Build() is not { } template)
        {
            Problem = Localizer.Instance["Template.Problem.VariableLine"];
            return;
        }

        Problem = PrefixTemplateService.Validate(template) is [var first, ..]
            ? Format.Text("Template.Problem." + first, ("max", PrefixTemplateService.MaxNameLength))
            : string.Empty;
    }

    private bool CanSave() => Problem.Length == 0;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        if (Build() is { } template)
        {
            _dialog.Dismiss();
            await _save(template);
        }
    }

    [RelayCommand]
    private void Cancel() => _dialog.Dismiss();
}

/// <summary>Names the template saved from a game's prefix (docs/modules/03-prefix.md §4.1).</summary>
public sealed partial class SaveTemplateDialogViewModel(IDialog dialog, PrefixTemplate template, Func<PrefixTemplate, Task> save) : ViewModelBase
{
    public string Summary { get; } = TemplateText.Summary(template);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Name { get; set; } = template.Name ?? string.Empty;

    private bool CanSave() => !string.IsNullOrWhiteSpace(Name) && Name.Trim().Length <= PrefixTemplateService.MaxNameLength;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        dialog.Dismiss();
        await save(template with { Name = Name.Trim() });
    }

    [RelayCommand]
    private void Cancel() => dialog.Dismiss();
}
