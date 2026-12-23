using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Localization;
using Vintner.Services;

namespace Vintner.ViewModels.Library;

/// <summary>Editable copy of a <see cref="LaunchProfile"/>.</summary>
public sealed partial class ProfileEditorViewModel : ViewModelBase
{
    private readonly LaunchProfile _original;
    private readonly string _installDirectory;
    private readonly UiShell _shell;

    public ProfileEditorViewModel(LaunchProfile profile, string installDirectory, UiShell shell)
    {
        _original = profile;
        _installDirectory = installDirectory;
        _shell = shell;
        Name = profile.Name;
        IsDefault = profile.IsDefault;
        Executable = profile.Executable;
        Arguments = profile.Arguments;
        WorkingDirectory = profile.Settings.WorkingDirectory;
        CommandTemplate = profile.Settings.CommandTemplate;
        EnvironmentText = FormatEnvironment(profile.Settings.Environment);
    }

    public Guid Id => _original.Id;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial bool IsDefault { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    public partial string Executable { get; set; }

    [ObservableProperty]
    public partial string? Arguments { get; set; }

    [ObservableProperty]
    public partial string? WorkingDirectory { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InheritedText), nameof(ReplacesInherited))]
    public partial string? CommandTemplate { get; set; }

    /// <summary>The launch options used while this item has none: the game's, or those for all games.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InheritedText), nameof(ReplacesInherited))]
    public partial (string Line, bool IsGlobal)? Inherited { get; set; }

    /// <summary>Says which other launch options apply, or that this item's replace them.</summary>
    public string? InheritedText => Inherited is not { } inherited ? null
        : Format.Text(
            (string.IsNullOrWhiteSpace(CommandTemplate), inherited.IsGlobal) switch
            {
                (true, false) => "Profile.CommandTemplate.FromGame",
                (true, true) => "Profile.CommandTemplate.FromGlobal",
                (false, false) => "Profile.CommandTemplate.ReplacesGame",
                _ => "Profile.CommandTemplate.ReplacesGlobal",
            },
            ("line", inherited.Line));

    public bool ReplacesInherited => Inherited is not null && !string.IsNullOrWhiteSpace(CommandTemplate);

    [ObservableProperty]
    public partial string EnvironmentText { get; set; }

    public string DisplayName => string.IsNullOrWhiteSpace(Name)
        ? Format.Parenthetical(Localizer.Instance["Profile.Main"], Path.GetFileName(Executable))
        : Name;

    [RelayCommand]
    private async Task BrowseExecutable()
    {
        var path = await UiShell.PickFileAsync("Library.Picker.File");
        if (path is null)
        {
            return;
        }

        var relative = Path.GetRelativePath(_installDirectory, path);
        Executable = relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? path : relative;
    }

    public bool TryBuild(int sortOrder, out LaunchProfile profile, out string? error)
    {
        profile = null!;
        if (!TryParseEnvironment(EnvironmentText, out var environment, out var badLine))
        {
            error = Format.Text("Profile.Invalid", ("line", badLine));
            return false;
        }

        try
        {
            ShellWords.Split(Arguments);
            ShellWords.Split(CommandTemplate);
        }
        catch (FormatException ex)
        {
            error = Format.Text("Launch.Error.InvalidArguments", ("detail", ex.Message));
            return false;
        }

        if (string.IsNullOrWhiteSpace(Executable))
        {
            error = Format.Text("Launch.Error.ExecutableNotFound", ("path", string.Empty));
            return false;
        }

        profile = new LaunchProfile
        {
            Id = _original.Id,
            GameId = _original.GameId,
            Name = Name?.Trim() ?? string.Empty,
            IsDefault = IsDefault,
            SortOrder = sortOrder,
            Executable = Executable.Trim(),
            Arguments = Normalize(Arguments),
            Settings = _original.Settings with
            {
                WorkingDirectory = Normalize(WorkingDirectory),
                CommandTemplate = Normalize(CommandTemplate),
                Environment = environment.Count > 0 ? environment : null,
            },
        };
        error = null;
        return true;
    }

    /// <summary>Parses <c>NAME=value</c> lines; <c>-NAME</c> removes an inherited variable.</summary>
    internal static bool TryParseEnvironment(string? text, out Dictionary<string, string?> environment, out string badLine)
    {
        environment = new Dictionary<string, string?>(StringComparer.Ordinal);
        badLine = string.Empty;
        foreach (var raw in (text ?? string.Empty).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith('-') && IsName(line[1..]))
            {
                environment[line[1..]] = null;
                continue;
            }

            var eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0 || !IsName(line[..eq]))
            {
                badLine = line;
                return false;
            }

            environment[line[..eq]] = line[(eq + 1)..];
        }

        return true;
    }

    internal static string FormatEnvironment(Dictionary<string, string?>? environment) =>
        environment is null
            ? string.Empty
            : string.Join('\n', environment.Select(kv => kv.Value is null ? "-" + kv.Key : $"{kv.Key}={kv.Value}"));

    private static bool IsName(string s) =>
        s.Length > 0 && (char.IsLetter(s[0]) || s[0] == '_') && s.All(c => char.IsLetterOrDigit(c) || c == '_');

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
