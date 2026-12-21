using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Prefixes;
using Vintner.Localization;

namespace Vintner.ViewModels.Runtime;

/// <summary>How templates are named and described in the UI (docs/modules/03-prefix.md §4).</summary>
public static class TemplateText
{
    /// <summary>Locales offered when choosing one; any other can be typed.</summary>
    public static readonly string[] CommonLocales = ["ja_JP.UTF-8", "zh_CN.UTF-8", "zh_TW.UTF-8", "ko_KR.UTF-8", "en_US.UTF-8"];

    /// <summary>The translated name of a built-in template, the user's name for their own.</summary>
    public static string Name(PrefixTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return template.IsBuiltIn || string.IsNullOrEmpty(template.Name) ? Localizer.Instance["Template." + template.Id] : template.Name;
    }

    /// <summary>The name of the template a prefix got; it may have been deleted since.</summary>
    public static string NameOf(string id, PrefixTemplateService? templates) =>
        (templates?.Find(id) ?? PrefixTemplate.Find(id)) is { } template ? Name(template) : Localizer.Instance["Template.Deleted"];

    public static OptionItem Option(PrefixTemplate template) => OptionItem.Fixed(template.Id, Name(template));

    /// <summary>What applying it does, in a line: "Locale ja_JP.UTF-8, Japanese font replacement, …".</summary>
    public static string Summary(PrefixTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        var parts = new[]
        {
            template.Locale is { } locale ? Format.Text("Template.Summary.Locale", ("locale", locale)) : null,
            template.Fonts == FontReplacementSet.None ? null : Localizer.Instance["Template.Fonts." + template.Fonts],
            template.Verbs.Count > 0 ? Format.Text("Template.Summary.Verbs", ("verbs", string.Join(' ', template.Verbs))) : null,
            template.Environment is { Count: > 0 } environment
                ? Format.Text("Template.Summary.Variables", ("names", string.Join(' ', environment.Keys)))
                : null,
        };
        return parts.Any(p => p is not null) ? Format.List(parts) : Localizer.Instance["Template.Summary.Empty"];
    }
}

/// <summary>A template on the runtime page's template tab.</summary>
public sealed partial class TemplateItemViewModel(PrefixTemplate template, int prefixes, RuntimePageViewModel page) : ViewModelBase
{
    public PrefixTemplate Template { get; } = template;

    public string Name => TemplateText.Name(Template);

    public string Summary => TemplateText.Summary(Template);

    public bool IsBuiltIn => Template.IsBuiltIn;

    public bool IsUser => !Template.IsBuiltIn;

    /// <summary>"Used by 2 prefixes", empty when none.</summary>
    public string UsageText { get; } = prefixes > 0 ? Format.Text("Template.UsedBy", ("count", prefixes)) : string.Empty;

    [RelayCommand]
    private void Edit() => page.EditTemplate(this);

    [RelayCommand]
    private void Copy() => page.CopyTemplate(this);

    [RelayCommand]
    private Task Export() => page.ExportTemplateAsync(this);

    [RelayCommand]
    private void Delete() => page.ConfirmDeleteTemplate(this);
}
