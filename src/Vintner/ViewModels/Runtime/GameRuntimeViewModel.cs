using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Prefixes;
using Vintner.Core.Processes;
using Vintner.Core.Runners;
using Vintner.Core.Tracking;
using Vintner.Localization;
using Vintner.Services;
using Vintner.ViewModels.Dialogs;

namespace Vintner.ViewModels.Runtime;

/// <summary>One graphics component of a Wine prefix: not installed, or one of the downloaded versions.</summary>
public sealed partial class ComponentRowViewModel : ViewModelBase
{
    private readonly Action<ComponentRowViewModel>? _changed;

    public ComponentRowViewModel(ComponentKind kind, PrefixComponent? current, IEnumerable<InstalledComponent> downloaded, Action<ComponentRowViewModel> changed)
    {
        Kind = kind;
        var options = new List<OptionItem> { OptionItem.Localized(string.Empty, "Runtime.Component.NotInstalled") };
        options.AddRange(downloaded.Where(c => c.Kind == kind).Select(c => OptionItem.Fixed(c, c.Version)));

        // A version whose download was deleted stays selectable as the current one.
        if (current is not null && !options.Any(o => o.Value is InstalledComponent c && c.Version == current.Version))
        {
            options.Insert(1, OptionItem.Fixed(current.Version, current.Version));
        }

        Options = options;
        SelectedOption = current is null
            ? options[0]
            : options.First(o => (o.Value as InstalledComponent)?.Version == current.Version || o.Value as string == current.Version);
        _changed = changed;
    }

    public ComponentKind Kind { get; }

    public string Name => ComponentLayout.Name(Kind);

    public string Description => Localizer.Instance[$"Component.{Kind}.Description"];

    public IReadOnlyList<OptionItem> Options { get; }

    [ObservableProperty]
    public partial OptionItem SelectedOption { get; set; }

    /// <summary>The download to install, null to remove; unchanged when a kept (deleted) version is picked.</summary>
    public InstalledComponent? Selected => SelectedOption.Value as InstalledComponent;

    public bool IsRemoval => SelectedOption.Value is "";

    partial void OnSelectedOptionChanged(OptionItem value) => _changed?.Invoke(this);
}

/// <summary>
/// The "Runtime" tab of the game detail page: prefix, runner, prefix tools, winetricks,
/// locale and wrappers (docs/06-ui-design.md §4.4). Linux only.
/// </summary>
public sealed partial class GameRuntimeViewModel : ViewModelBase
{
    /// <summary>Common winetricks verbs offered as one-click suggestions.</summary>
    public static IReadOnlyList<string> SuggestedVerbs { get; } =
        ["vcrun2022", "d3dx9", "dotnet48", "quartz", "lavfilters", "cjkfonts", "corefonts", "fakejapanese", "win10"];

    private static readonly string[] Locales = Runtime.TemplateText.CommonLocales;
    private static Task<HashSet<string>>? _availableLocales;

    private readonly LibraryService _library;
    private readonly PrefixService _prefixes;
    private readonly PrefixTemplateService _templates;
    private readonly RunnerService _runners;
    private readonly IProcessRunner _processes;
    private readonly GameSessionService _sessions;
    private readonly UiShell _shell;
    private readonly Core.Settings.ISettingsService _settings;
    private Game _game;
    private bool _syncing;

    public GameRuntimeViewModel(
        Game game,
        LibraryService library,
        PrefixService prefixes,
        PrefixTemplateService templates,
        RunnerService runners,
        IProcessRunner processes,
        GameSessionService sessions,
        UiShell shell,
        Core.Settings.ISettingsService settings)
    {
        _settings = settings;
        _game = game;
        _library = library;
        _prefixes = prefixes;
        _templates = templates;
        Templates = [.. templates.All.Select(Runtime.TemplateText.Option)];
        templates.Changed += OnTemplatesChanged;
        _runners = runners;
        _processes = processes;
        _sessions = sessions;
        _shell = shell;
        LaunchOptions = new LaunchOptionsEditorViewModel(program => runners.FindProgram(program) is not null);
        LaunchOptions.SetTarget(new LaunchOptionTarget(IsTranslated, false));
        LaunchOptions.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LaunchOptionsEditorViewModel.Text) or nameof(LaunchOptionsEditorViewModel.IsValid))
            {
                OnPropertyChanged(nameof(IsDirty));
                OnPropertyChanged(nameof(CanSave));
                OnPropertyChanged(nameof(GlobalOptionsText));
            }
        };
        LocaleOptions =
        [
            .. IsTranslated
                ? [OptionItem.Localized(string.Empty, "Runtime.Locale.Auto"), OptionItem.Localized(LaunchSettings.NoLocale, "Runtime.Locale.None")]
                : new[] { OptionItem.Localized(string.Empty, "Runtime.Locale.None") },
            .. Locales.Select(l => OptionItem.Fixed(l, l)),
        ];
        _prefixes.Changed += OnPrefixesChanged;
        _runners.Changed += OnPrefixesChanged;
        LoadWrappers(game);
        LoadAsync().Forget();
        DetectVisualNovelAsync().Forget();
    }

    partial void OnLooksLikeVisualNovelChanged(bool value) => OnPropertyChanged(nameof(ShowTemplateSuggestion));

    private async Task DetectVisualNovelAsync()
    {
        if (IsTranslated)
        {
            LooksLikeVisualNovel = await Task.Run(() => Vintner.Core.Metadata.VisualNovelHints.Detect(_game.InstallDirectory, _game.Title));
        }
    }

    public bool IsTranslated => _game.Kind == GameKind.Translated;

    // ---- Prefix & runner ----
    [ObservableProperty]
    public partial List<OptionItem> PrefixChoices { get; set; } = [];

    [ObservableProperty]
    public partial OptionItem? SelectedPrefixChoice { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrefixPath), nameof(PrefixStateText), nameof(IsSharedPrefix), nameof(InstalledVerbsText), nameof(HasPrefix),
        nameof(TemplateText), nameof(FontReplacementsText), nameof(ShowTemplateSuggestion), nameof(CanApplyTemplate))]
    public partial Prefix? Prefix { get; set; }

    // ---- Templates (docs/modules/03-prefix.md §4) ----
    [ObservableProperty]
    public partial List<OptionItem> Templates { get; set; } = [];

    private void OnTemplatesChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        var selected = SelectedTemplate?.Value as string;
        Templates = [.. _templates.All.Select(Runtime.TemplateText.Option)];
        SelectedTemplate = Templates.FirstOrDefault(t => (string)t.Value == selected) ?? Templates[0];
        OnPropertyChanged(nameof(TemplateText));
    });

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedTemplateSummary))]
    public partial OptionItem? SelectedTemplate { get; set; }

    /// <summary>What the chosen template would do, before applying it.</summary>
    public string SelectedTemplateSummary =>
        _templates.Find(SelectedTemplate?.Value as string) is { } template ? Runtime.TemplateText.Summary(template) : string.Empty;

    public string TemplateText => Prefix?.TemplateId is { } id
        ? Format.Text("Runtime.Template.Current", ("template", Runtime.TemplateText.NameOf(id, _templates)))
        : Localizer.Instance["Runtime.Template.None"];

    public string FontReplacementsText => Prefix is { FontReplacements.Count: > 0 } prefix
        ? string.Join(", ", prefix.FontReplacements.Values.Distinct(StringComparer.Ordinal))
        : string.Empty;

    /// <summary>The game looks like a visual novel but its prefix has no template yet.</summary>
    [ObservableProperty]
    public partial bool LooksLikeVisualNovel { get; set; }

    public bool ShowTemplateSuggestion => LooksLikeVisualNovel && Prefix is { TemplateId: null, IsExternal: false };

    public bool CanApplyTemplate => Prefix is { IsExternal: false };

    [RelayCommand]
    private void ApplyTemplate()
    {
        if (Prefix is not null && _templates.Find(SelectedTemplate?.Value as string) is { } template)
        {
            _prefixes.ApplyTemplate(Prefix, template);
            _shell.Info(Format.Text("Runtime.Template.Queued", ("template", Runtime.TemplateText.Name(template))));
        }
    }

    /// <summary>Keeps this prefix's locale, fonts, verbs and environment as a template of the user's.</summary>
    [RelayCommand]
    private void SaveAsTemplate()
    {
        if (Prefix is not { } prefix)
        {
            return;
        }

        var template = _templates.FromPrefix(prefix, PrefixLayout.InstalledVerbs(prefix.Path), _game.Title);
        _shell.ShowDialog(dialog => new SaveTemplateDialogViewModel(dialog, template, async named =>
        {
            try
            {
                var saved = await _templates.SaveAsync(named);
                _shell.Info(Format.Text("Template.Saved", ("name", Runtime.TemplateText.Name(saved))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                _shell.Error(ex);
            }
        }));
    }

    [RelayCommand]
    private void ApplySuggestedTemplate()
    {
        if (Prefix is not null)
        {
            var template = _templates.ForVisualNovel(_game);
            SelectedTemplate = Templates.First(t => (string)t.Value == template.Id);
            ApplyTemplate();
        }
    }

    public bool HasPrefix => Prefix is not null;

    // ---- Graphics components (docs/modules/02-runners.md §8) ----
    public ObservableCollection<ComponentRowViewModel> Components { get; } = [];

    /// <summary>Components can be installed (the prefix uses Wine); Proton bundles its own.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowProtonComponentsHint))]
    public partial bool IsWinePrefix { get; set; }

    public bool ShowProtonComponentsHint => !IsWinePrefix;

    private void OnComponentChanged(ComponentRowViewModel row)
    {
        if (_syncing || Prefix is null || (row.Selected is null && !row.IsRemoval))
        {
            return;
        }

        _prefixes.SetComponent(Prefix, row.Kind, row.Selected);
    }

    public string PrefixPath => Prefix?.Path ?? string.Empty;

    public bool IsSharedPrefix => Prefix?.IsShared == true;

    public string PrefixStateText => Prefix is null
        ? string.Empty
        : Localizer.Instance[PrefixLayout.IsInitialized(Prefix.Path) ? "Prefix.State.Ready" : "Prefix.State.Uninitialized"];

    [ObservableProperty]
    public partial List<OptionItem> RunnerOptions { get; set; } = [];

    /// <summary>What the game would start with now; null before loading and when nothing suits.</summary>
    [ObservableProperty]
    public partial Runner? CurrentRunner { get; set; }

    public IReadOnlyList<Runner> InstalledRunners => _runners.Runners;

    [ObservableProperty]
    public partial OptionItem? SelectedRunner { get; set; }

    // ---- Winetricks ----
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallVerbsCommand))]
    public partial string VerbsText { get; set; } = string.Empty;

    public string InstalledVerbsText
    {
        get
        {
            var verbs = Prefix is null ? [] : PrefixLayout.InstalledVerbs(Prefix.Path);
            return verbs.Count == 0 ? Localizer.Instance["Runtime.Winetricks.None"] : string.Join(", ", verbs);
        }
    }

    // ---- Locale & wrappers ----
    public IReadOnlyList<OptionItem> LocaleOptions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty), nameof(CanSave))]
    public partial OptionItem? SelectedLocale { get; set; }

    /// <summary>Start through an ASCII-only path (<see cref="PathAlias"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty), nameof(CanSave))]
    public partial bool AsciiPath { get; set; }

    /// <summary>Only a folder with other characters has a use for it.</summary>
    public bool OffersAsciiPath => IsTranslated && (AsciiPath || PathAlias.IsNeeded(_game.InstallDirectory));

    /// <summary>What "automatic" stands for in this game: its prefix's locale, or a guess from names.</summary>
    public string? AutomaticLocaleText =>
        !IsTranslated || SelectedLocale?.Value is not "" ? null
        : Prefix?.Settings.Locale is { } locale ? Format.Text("Runtime.Locale.Auto.Prefix", ("locale", locale))
        : LocaleGuess.For(_game.Title, _game.InstallDirectory, _game.DefaultProfile?.Executable) is { } guess ? Format.Text("Runtime.Locale.Auto.Guess", ("locale", guess))
        : Localizer.Instance["Runtime.Locale.Auto.Desktop"];

    /// <summary>Install the fonts that come with the game in its prefix (<see cref="GameFonts"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty), nameof(CanSave))]
    public partial bool InstallGameFonts { get; set; } = true;

    /// <summary>Names of the fonts that come with the game; null when it has none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGameFonts))]
    public partial string? GameFontNames { get; set; }

    public bool HasGameFonts => GameFontNames is not null;

    private IReadOnlyList<string> FindGameFonts() =>
        _game.DefaultProfile?.ResolveExecutablePath(_game.InstallDirectory) is { } executable && Path.GetDirectoryName(executable) is { } directory
            ? GameFonts.Find(directory)
            : [];

    [ObservableProperty]
    public partial string? LocaleWarning { get; set; }

    /// <summary>Proton, DXVK, gamescope and wrapper options written into the game's launch options line.</summary>
    public LaunchOptionsEditorViewModel LaunchOptions { get; }

    /// <summary>Launch items with a line of their own, for which this one does nothing; null when there are none.</summary>
    public string? OverriddenText =>
        _game.LaunchProfiles.Where(p => !string.IsNullOrWhiteSpace(p.Settings.CommandTemplate)).OrderBy(p => p.SortOrder)
            .Select(p => string.IsNullOrWhiteSpace(p.Name) ? Localizer.Instance["Profile.Main"] : p.Name).ToList() is { Count: > 0 } names
            ? Format.Text("Runtime.LaunchOptions.Overridden", ("names", Format.List(names)))
            : null;

    /// <summary>What becomes of the launch options set for all games.</summary>
    public string? GlobalOptionsText =>
        Normalize(_settings.Current.Launch.CommandTemplate) is not { } global ? null
        : Format.Text(Normalize(LaunchOptions.Text) is null ? "Runtime.LaunchOptions.Global" : "Runtime.LaunchOptions.GlobalReplaced", ("line", global));

    /// <summary>The user wants to see the launch items.</summary>
    public event EventHandler? LaunchSettingsRequested;

    [RelayCommand]
    private void ShowLaunchSettings() => LaunchSettingsRequested?.Invoke(this, EventArgs.Empty);

    private string? DescribeAutomaticDlls() =>
        IsTranslated && _game.DefaultProfile?.ResolveExecutablePath(_game.InstallDirectory) is { } executable && Path.GetDirectoryName(executable) is { } directory
        && GameDlls.Find(directory) is { Count: > 0 } dlls
            ? Format.Text("DllOverride.Automatic", ("dlls", Format.List(dlls.Select(d => d + ".dll"))))
            : null;

    /// <summary>The line as shown when the page was loaded (older separate wrapper settings folded in).</summary>
    private string? _loadedLaunchOptions;

    public bool IsDirty =>
        Normalize((string?)SelectedLocale?.Value) != _game.Settings.Locale
        || InstallGameFonts != (_game.Settings.GameFonts != false)
        || AsciiPath != (_game.Settings.AsciiPath == true)
        || Normalize(LaunchOptions.Text) != _loadedLaunchOptions;

    public bool CanSave => IsDirty && LaunchOptions.IsValid;

    public void Detach()
    {
        _prefixes.Changed -= OnPrefixesChanged;
        _runners.Changed -= OnPrefixesChanged;
        _templates.Changed -= OnTemplatesChanged;
    }

    public void Update(Game game)
    {
        // Switched on from a notification or a finding: not an edit made here.
        if (AsciiPath == (_game.Settings.AsciiPath == true))
        {
            AsciiPath = game.Settings.AsciiPath == true;
        }

        var moved = _game.InstallDirectory != game.InstallDirectory;
        _game = game;
        if (moved)
        {
            // Fonts, DLLs and the characters of the path are read from the folder.
            OnPropertyChanged(nameof(OffersAsciiPath));
            LoadAsync().Forget();
        }

        OnPropertyChanged(nameof(OverriddenText));
        OnPropertyChanged(nameof(GlobalOptionsText));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CanSave));
    }

    [RelayCommand]
    private async Task SaveWrappers()
    {
        var copy = await _library.GetAsync(_game.Id);
        if (copy is null)
        {
            return;
        }

        // The wrappers are part of the launch options line now; the separate settings are cleared.
        var line = Normalize(LaunchOptions.Text);
        copy.Settings = copy.Settings with
        {
            Locale = Normalize((string?)SelectedLocale?.Value),
            CommandTemplate = line,
            AsciiPath = AsciiPath ? true : null,
            GameFonts = InstallGameFonts ? null : false,
            GameMode = null,
            MangoHud = null,
            Gamescope = null,
            GamescopeArguments = null,
        };
        await _library.UpdateAsync(copy);
        if (!InstallGameFonts && Prefix is { IsShared: false } prefix && PrefixLayout.DriveC(prefix.Path) is { } drive)
        {
            // Switched off: the copies made so far go too (a shared prefix may need them for another game).
            try
            {
                GameFonts.Remove(FindGameFonts(), Path.Combine(drive, "windows", "Fonts"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _shell.Error(ex);
            }
        }

        _game = copy;
        _loadedLaunchOptions = line;
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CanSave));
        _shell.Success(Localizer.Instance["Common.Saved"]);
    }

    [RelayCommand]
    private void OpenPrefixFolder()
    {
        if (Prefix is not null)
        {
            var path = PrefixLayout.DriveC(Prefix.Path) ?? Prefix.Path;
            Directory.CreateDirectory(path);
            UiShell.OpenFolder(path);
        }
    }

    [RelayCommand]
    private void RunTool(PrefixTool tool)
    {
        if (Prefix is not null)
        {
            _prefixes.RunTool(Prefix, tool);
        }
    }

    [RelayCommand]
    private async Task RunExecutable()
    {
        if (Prefix is null)
        {
            return;
        }

        var file = await UiShell.PickFileAsync("Runtime.RunExe.Picker");
        if (file is not null)
        {
            _prefixes.RunExecutable(Prefix, file);
        }
    }

    [RelayCommand]
    private async Task KillAll()
    {
        if (Prefix is null)
        {
            return;
        }

        try
        {
            await _prefixes.KillAllAsync(Prefix);
        }
        catch (Exception ex) when (ex is RunnerException or System.ComponentModel.Win32Exception or IOException)
        {
            _shell.Error(ex);
        }
    }

    [RelayCommand]
    private void AddVerb(string verb) =>
        VerbsText = string.IsNullOrWhiteSpace(VerbsText) ? verb : $"{VerbsText.Trim()} {verb}";

    private bool CanInstallVerbs() => ParseVerbs(VerbsText) is { Count: > 0 };

    [RelayCommand(CanExecute = nameof(CanInstallVerbs))]
    private void InstallVerbs()
    {
        var verbs = ParseVerbs(VerbsText);
        if (Prefix is null || verbs is null)
        {
            return;
        }

        _prefixes.InstallVerbs(Prefix, verbs);
        VerbsText = string.Empty;
    }

    /// <summary>Installs one component into the game's prefix (from a finding in the launch log).</summary>
    public bool InstallVerb(string verb)
    {
        if (Prefix is null)
        {
            return false;
        }

        _prefixes.InstallVerbs(Prefix, [verb]);
        return true;
    }

    /// <summary>Space-separated verbs, or null when any of them is invalid.</summary>
    internal static List<string>? ParseVerbs(string? text)
    {
        var verbs = (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();
        return verbs.All(PrefixService.IsValidVerb) ? verbs : null;
    }

    partial void OnSelectedPrefixChoiceChanged(OptionItem? value)
    {
        if (_syncing || value is null)
        {
            return;
        }

        var id = (Guid)value.Value;
        if (id != Prefix?.Id)
        {
            AssignAsync(id == Guid.Empty ? null : id).Forget();
        }
    }

    partial void OnSelectedRunnerChanged(OptionItem? value)
    {
        if (_syncing || value?.Value is not string reference || Prefix is null)
        {
            return;
        }

        SetRunnerAsync(Prefix, reference).Forget();
    }

    partial void OnSelectedLocaleChanged(OptionItem? value)
    {
        OnPropertyChanged(nameof(AutomaticLocaleText));
        CheckLocaleAsync((string?)value?.Value).Forget();
    }

    private async Task AssignAsync(Guid? sharedId)
    {
        try
        {
            await _prefixes.AssignAsync(_game, sharedId);
        }
        catch (Exception ex) when (ex is RunnerException or InvalidOperationException)
        {
            _shell.Error(ex);
        }
    }

    /// <summary>Back to a runner the game ran well with (from the launch log); the user confirms a change between Proton and Wine.</summary>
    public async Task SwitchRunnerAsync(Runner runner, Action launch)
    {
        ArgumentNullException.ThrowIfNull(runner);
        if (Prefix is not { } prefix)
        {
            return;
        }

        var reference = RunnerRef.Exact(runner.Id);
        await SetRunnerAsync(prefix, reference.ToString());
        if (prefix.ParsedRunnerRef == reference)
        {
            _shell.Info(Format.Text("Launch.Fix.LastRunner.Done", ("runner", runner.DisplayName)), null, Localizer.Instance["Launch.Play"], launch);
        }
    }

    private async Task SetRunnerAsync(Prefix prefix, string reference)
    {
        try
        {
            if (_prefixes.NeedsOtherPrefix(prefix, RunnerRef.Parse(reference)))
            {
                await OfferOtherPrefixAsync(prefix, RunnerRef.Parse(reference));
                return;
            }

            await _prefixes.SetRunnerAsync(prefix, RunnerRef.Parse(reference));
        }
        catch (RunnerException ex)
        {
            _shell.Error(ex);
            await LoadAsync();
        }
    }

    /// <summary>Proton and Wine cannot share a prefix: asks whether the game should move to one of the other type.</summary>
    private async Task OfferOtherPrefixAsync(Prefix prefix, RunnerRef reference)
    {
        // Nothing has changed yet: the page keeps showing the current runner.
        await LoadAsync();
        var runner = _runners.Resolve(reference)!;
        var existing = await _prefixes.FindDedicatedAsync(_game.Id, runner.Type);
        var message = Format.Text(
            existing is null ? "Prefix.Move.Create" : "Prefix.Move.Reuse",
            ("runner", runner.DisplayName),
            ("from", prefix.RunnerType.ToString()),
            ("to", runner.Type.ToString()));
        var files = Localizer.Instance[prefix.IsShared ? "Prefix.Move.SharedFiles" : "Prefix.Move.Files"];
        if (prefix is { IsShared: false, RunnerType: RunnerType.Wine })
        {
            files += Environment.NewLine + Environment.NewLine + Localizer.Instance["Prefix.Move.LinkedFiles"];
        }

        _shell.ShowDialog(dialog => new ConfirmDialogViewModel(
            dialog,
            Format.Text("Prefix.Move.Title", ("runner", runner.DisplayName)),
            message + Environment.NewLine + Environment.NewLine + files,
            Localizer.Instance["Prefix.Move.Confirm"],
            _ =>
            {
                Move(prefix, reference);
                return Task.CompletedTask;
            },
            isDanger: false));
    }

    private void Move(Prefix prefix, RunnerRef reference)
    {
        if (_sessions.GetActive(_game.Id) is not null)
        {
            _shell.Error(new RunnerException(LocalizableText.Of("Prefix.Error.GameRunning")));
            return;
        }

        try
        {
            _prefixes.MoveToRunner(_game, prefix, reference, _templates.Find(prefix.TemplateId));
            _shell.Info(Localizer.Instance["Prefix.Move.Queued"]);
        }
        catch (RunnerException ex)
        {
            _shell.Error(ex);
        }
    }

    private void OnPrefixesChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() => LoadAsync().Forget());

    private async Task LoadAsync()
    {
        if (!IsTranslated)
        {
            return;
        }

        var game = await _library.GetAsync(_game.Id) ?? _game;
        var prefix = await _prefixes.EnsureForGameAsync(game);
        var all = await _prefixes.GetAllAsync();
        var shared = all.Where(p => p.IsShared).ToList();
        var dedicated = all.Where(p => p.OwnerGameId == game.Id && !p.IsShared).ToList();
        var runner = _runners.Resolve(prefix.ParsedRunnerRef, PrefixLayout.IsInitialized(prefix.Path) ? prefix.RunnerType : null);
        var ignored = await Task.Run(() => ProtonOptionSupport.Ignored(runner));

        _syncing = true;
        try
        {
            Prefix = prefix;
            SelectedTemplate = Templates.FirstOrDefault(t => (string)t.Value == prefix.TemplateId)
                               ?? Templates.First(t => (string)t.Value == (LooksLikeVisualNovel
                                   ? _templates.ForVisualNovel(_game).Id
                                   : PrefixTemplate.DefaultId));
            // After a move between Proton and Wine the game has one of each.
            List<OptionItem> choices = dedicated.Count > 1
                ? [.. dedicated.Select(p => OptionItem.Fixed(p.Id, Format.Text("Runtime.Prefix.DedicatedOf", ("type", p.RunnerType.ToString()))))]
                : [OptionItem.Localized(Guid.Empty, "Runtime.Prefix.Dedicated")];
            choices.AddRange(shared.Select(p => OptionItem.Fixed(p.Id, Format.Text("Runtime.Prefix.Shared", ("name", p.Name)))));
            PrefixChoices = choices;
            SelectedPrefixChoice = choices.FirstOrDefault(c => c.Value is Guid id && id == prefix.Id) ?? (prefix.IsShared ? null : choices[0]);

            var runners = RunnerChoices.Build(
                _runners, "Runner.Choice.Default", PrefixLayout.IsInitialized(prefix.Path) ? prefix.RunnerType : null);
            var selected = RunnerChoices.Select(runners, prefix.RunnerRef);
            RunnerOptions = runners;
            SelectedRunner = selected;

            IsWinePrefix = !prefix.IsExternal && (runner?.Type ?? prefix.RunnerType) == RunnerType.Wine;
            LaunchOptions.SetTarget(new LaunchOptionTarget(true, (runner?.Type ?? prefix.RunnerType) == RunnerType.Proton)
            {
                Runner = runner?.DisplayName,
                Ignored = ignored,
            });
            Components.Clear();
            if (IsWinePrefix)
            {
                foreach (var kind in Enum.GetValues<ComponentKind>())
                {
                    Components.Add(new ComponentRowViewModel(kind, prefix.Components.FirstOrDefault(c => c.Kind == kind), _runners.Components, OnComponentChanged));
                }
            }
        }
        finally
        {
            _syncing = false;
        }

        CurrentRunner = runner;
        LaunchOptions.AutomaticDlls = await Task.Run(DescribeAutomaticDlls);
        var fonts = await Task.Run(FindGameFonts);
        GameFontNames = fonts.Count > 0 ? Format.List(fonts.Select(f => Path.GetFileName(f))) : null;
        OnPropertyChanged(nameof(AutomaticLocaleText));
        OnPropertyChanged(nameof(InstalledVerbsText));
        OnPropertyChanged(nameof(PrefixStateText));
    }

    private void LoadWrappers(Game game)
    {
        AsciiPath = game.Settings.AsciiPath == true;
        InstallGameFonts = game.Settings.GameFonts != false;
        var locale = game.Settings.Locale ?? string.Empty;
        SelectedLocale = LocaleOptions.FirstOrDefault(o => (string)o.Value == locale) ?? OptionItem.Fixed(locale, locale);
        LoadLaunchOptions(game.Settings);
        _loadedLaunchOptions = Normalize(LaunchOptions.Text);
    }

    private static bool HasSeparateWrappers(LaunchSettings settings) =>
        settings.GameMode == true || settings.MangoHud == true || settings.Gamescope == true;

    /// <summary>
    /// Shows the game's launch options line. Games saved before the editor existed have GameMode,
    /// MangoHud and gamescope as separate settings: they are shown in the line and moved there on save.
    /// </summary>
    private void LoadLaunchOptions(LaunchSettings settings)
    {
        if (!HasSeparateWrappers(settings))
        {
            LaunchOptions.Load(settings.CommandTemplate);
            return;
        }

        LaunchOptionsLine line;
        try
        {
            line = LaunchOptionsLine.Parse(settings.CommandTemplate);
            if (settings.Gamescope == true)
            {
                line.Gamescope = true;
                line.GamescopeArguments.AddRange(ShellWords.Split(settings.GamescopeArguments));
            }
        }
        catch (FormatException)
        {
            LaunchOptions.Load(settings.CommandTemplate);
            return;
        }

        line.SetWrapper("gamemoderun", settings.GameMode == true);
        line.SetWrapper("mangohud", settings.MangoHud == true, "gamemoderun");
        LaunchOptions.Load(line);
    }

    private async Task CheckLocaleAsync(string? locale)
    {
        if (string.IsNullOrEmpty(locale) || locale == LaunchSettings.NoLocale)
        {
            LocaleWarning = null;
            return;
        }

        var available = await (_availableLocales ??= LoadLocalesAsync(_processes));
        LocaleWarning = available.Count == 0 || available.Contains(NormalizeLocale(locale))
            ? null
            : Format.Text("Runtime.Locale.Missing", ("locale", locale));
    }

    private static async Task<HashSet<string>> LoadLocalesAsync(IProcessRunner processes)
    {
        try
        {
            var result = await processes.RunAsync(new ProcessSpec { Command = ["locale", "-a"] });
            return result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(NormalizeLocale)
                .ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return [];
        }
    }

    /// <summary><c>ja_JP.UTF-8</c> and <c>ja_JP.utf8</c> name the same locale.</summary>
    internal static string NormalizeLocale(string locale) =>
        locale.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
