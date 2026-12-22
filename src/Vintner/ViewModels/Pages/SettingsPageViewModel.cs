using System.Reflection;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using Vintner.Core.Appearance;
using Vintner.Core.Games;
using Vintner.Core.Launching;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Metadata;
using Vintner.Core.Net;
using Vintner.Core.Platform;
using Vintner.Core.Settings;
using Vintner.Core.Storage;
using Vintner.Core.Tasks;
using Vintner.Infrastructure.Net;
using Vintner.Localization;
using Vintner.Services;
using Vintner.ViewModels.Dialogs;

namespace Vintner.ViewModels.Pages;

public sealed partial class SettingsPageViewModel : PageViewModel
{
    private readonly ISettingsService _settings;
    private readonly ITaskQueue _tasks;
    private readonly ICredentialStore _credentials;
    private readonly MetadataService _metadata;
    private readonly LibraryService _library;
    private readonly UiShell _shell;
    private readonly Core.Fonts.FontService? _fonts;
    private readonly Core.Prefixes.PrefixTemplateService? _templates;
    private readonly ILibraryArchive _archives;
    private readonly CollectionService _collections;
    private readonly IAutostart _autostart;
    private readonly ITrayHost _tray;
    private readonly StorageService? _storage;
    private readonly VintnerHttp _http;
    private bool _syncing;

    public SettingsPageViewModel(
        ISettingsService settings,
        ITaskQueue tasks,
        IAppPaths paths,
        ICredentialStore credentials,
        MetadataService metadata,
        LibraryService library,
        UiShell shell,
        ILibraryArchive archives,
        CollectionService collections,
        IAutostart autostart,
        ITrayHost tray,
        VintnerHttp http,
        Core.Fonts.FontService? fonts = null,
        Core.Prefixes.PrefixTemplateService? templates = null,
        StorageService? storage = null)
        : base("Nav.Settings", MaterialIconKind.Cog)
    {
        _templates = templates;
        if (templates is not null)
        {
            templates.Changed += (_, _) => Dispatcher.UIThread.Post(() => SyncGalgameTemplates(settings.Current));
        }

        _storage = storage;
        _http = http;
        _archives = archives;
        _collections = collections;
        _autostart = autostart;
        _tray = tray;
        _tray.AvailabilityChanged += (_, _) => Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(TrayAvailable)));
        _fonts = fonts;
        _settings = settings;
        _tasks = tasks;
        _credentials = credentials;
        _metadata = metadata;
        _library = library;
        _shell = shell;
        Paths = paths;
        Categories =
        [
            new SettingsCategory("appearance", MaterialIconKind.PaletteOutline, "Settings.Appearance"),
            new SettingsCategory("system", MaterialIconKind.Monitor, "Settings.System"),
            new SettingsCategory("launch", MaterialIconKind.RocketLaunchOutline, "Settings.Launch", startsGroup: true),
            new SettingsCategory("metadata", MaterialIconKind.TagTextOutline, "Settings.Metadata"),
            .. fonts is null ? Array.Empty<SettingsCategory>() : [new SettingsCategory("fonts", MaterialIconKind.FormatFont, "Settings.Fonts")],
            new SettingsCategory("install", MaterialIconKind.FolderOutline, "Settings.Install"),
            .. OperatingSystem.IsWindows() ? [new SettingsCategory("localeEmulator", MaterialIconKind.Translate, null, "Locale Emulator")] : Array.Empty<SettingsCategory>(),
            new SettingsCategory("steam", MaterialIconKind.Steam, null, "Steam", startsGroup: true),
            new SettingsCategory("network", MaterialIconKind.Web, "Settings.Network"),
            new SettingsCategory("credentials", MaterialIconKind.KeyOutline, "Settings.Credentials"),
            new SettingsCategory("backup", MaterialIconKind.ArchiveOutline, "Settings.Backup", startsGroup: true),
            new SettingsCategory("diagnostics", MaterialIconKind.TextBoxSearchOutline, "Settings.Diagnostics"),
            new SettingsCategory("about", MaterialIconKind.InformationOutline, "Settings.About"),
            .. IsDeveloperMode ? [new SettingsCategory("developer", MaterialIconKind.CodeTags, "Settings.Developer")] : Array.Empty<SettingsCategory>(),
        ];
        SelectedCategory = Categories[0];
        TitleLanguages = Enum.GetValues<TitleLanguage>().Select(v => OptionItem.Localized(v, $"Settings.TitleLanguage.{v}")).ToList();
        NsfwModes = Enum.GetValues<NsfwMode>().Select(v => OptionItem.Localized(v, $"Settings.Nsfw.{v}")).ToList();
        PlaytimeModes = Enum.GetValues<PlaytimeMode>().Where(m => m != PlaytimeMode.Inherit)
            .Select(v => OptionItem.Localized(v, $"Playtime.Mode.{v}")).ToList();
        ProxyModes = Enum.GetValues<ProxyMode>().Select(v => OptionItem.Localized(v, $"Settings.Proxy.{v}")).ToList();
        LoadCredentials();

        Languages =
        [
            OptionItem.Localized(UiLanguage.System, "Settings.Language.System"),
            OptionItem.Fixed("en", "English"),
            OptionItem.Fixed("zh-Hans", "简体中文"),
            OptionItem.Fixed("ja", "日本語"),
        ];
        Themes = Enum.GetValues<ThemeMode>().Select(v => OptionItem.Localized(v, $"Settings.Theme.{v}")).ToList();
        Accents = Enum.GetValues<AccentMode>().Select(v => OptionItem.Localized(v, $"Settings.Accent.{v}")).ToList();

        SyncFrom(settings.Current);
        LoadFontsAsync().Forget();
        CountElsewhereAsync().Forget();
        settings.Changed += (_, s) => Dispatcher.UIThread.Post(() => SyncFrom(s));
        Localizer.Instance.CultureChanged += (_, _) =>
        {
            foreach (var option in Languages.Concat(Themes).Concat(Accents).Concat(TitleLanguages).Concat(NsfwModes).Concat(PlaytimeModes).Concat(ProxyModes).Concat(Categories))
            {
                option.RefreshLabel();
            }
        };
    }

    public IAppPaths Paths { get; }

    public IReadOnlyList<OptionItem> Languages { get; }

    public IReadOnlyList<OptionItem> Themes { get; }

    public IReadOnlyList<OptionItem> Accents { get; }

    /// <summary>The settings categories in the page's left island (Figma "Settings v2"); one is shown at a time.</summary>
    public IReadOnlyList<SettingsCategory> Categories { get; }

    [ObservableProperty]
    public partial OptionItem SelectedCategory { get; set; }

    /// <summary>Shows the category with this id (see <see cref="Categories"/>).</summary>
    partial void OnSelectedCategoryChanged(OptionItem value)
    {
        // Prefixes and runners come and go elsewhere in the app.
        if (value?.Value is "install")
        {
            CountElsewhereAsync().Forget();
        }
    }

    public void ShowCategory(string id) => SelectedCategory = Categories.First(c => (string)c.Value == id);


    [ObservableProperty]
    public partial OptionItem? SelectedLanguage { get; set; }

    [ObservableProperty]
    public partial OptionItem? SelectedTheme { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomAccent))]
    public partial OptionItem? SelectedAccent { get; set; }

    [ObservableProperty]
    public partial string? CustomAccentColor { get; set; }


    [ObservableProperty]
    public partial bool ReduceMotion { get; set; }

    [ObservableProperty]
    public partial string? GlobalCommandTemplate { get; set; }

    [ObservableProperty]
    public partial string? GlobalExtraArguments { get; set; }

    // ---- Backup and migration (FR-LIB-11) ----
    [ObservableProperty]
    public partial bool ExportMedia { get; set; } = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportLibraryCommand), nameof(ImportLibraryCommand))]
    public partial bool IsTransferring { get; set; }

    private bool CanTransfer() => !IsTransferring;

    [RelayCommand(CanExecute = nameof(CanTransfer))]
    private async Task ExportLibrary()
    {
        var name = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"vintner-export-{DateTime.Now:yyyyMMdd}.zip");
        if (await UiShell.SaveFileAsync("Backup.Export.Picker", name) is not { } path)
        {
            return;
        }

        IsTransferring = true;
        try
        {
            var manifest = await Task.Run(() => _archives.ExportAsync(path, ExportMedia));
            _shell.Success(Format.Text("Backup.Export.Done", ("games", manifest.Games), ("path", path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _shell.Error(ex);
        }
        finally
        {
            IsTransferring = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanTransfer))]
    private async Task ImportLibrary()
    {
        if (await UiShell.PickFileAsync("Backup.Import.Picker") is { } path)
        {
            await ShowImportAsync(path);
        }
    }

    public async Task ShowImportAsync(string path)
    {
        try
        {
            var preview = await _archives.PreviewAsync(path);
            _shell.ShowDialog(dialog => new ImportDialogViewModel(dialog, path, preview, _archives, _library, _collections, _shell));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _shell.Error(Localizer.Instance["Backup.Import.Invalid"], ex.Message);
        }
    }

    // ---- Diagnostics (docs/02-architecture.md §6.2) ----
    [ObservableProperty]
    public partial bool VerboseLogging { get; set; }

    partial void OnVerboseLoggingChanged(bool value) => Save(s => s with { Diagnostics = s.Diagnostics with { VerboseLogging = value } });

    /// <summary>Per-tag levels in logcat syntax; saved only when valid.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LogTagsValid))]
    public partial string LogTags { get; set; } = string.Empty;

    public bool LogTagsValid => Core.Diagnostics.LogFilter.IsValid(LogTags);

    private bool _logTagsLoaded;

    partial void OnLogTagsChanged(string value)
    {
        if (LogTagsValid)
        {
            var spec = value.Trim();
            Save(s => s with { Diagnostics = s.Diagnostics with { LogTags = spec.Length == 0 ? null : spec } });
        }
    }

    [RelayCommand]
    private void ShowLog() => _shell.ShowLog();

    [RelayCommand]
    private Task<bool> ExportDiagnostics() => _shell.ExportDiagnosticsAsync();

    // ---- Fonts & Galgame (Linux, docs/modules/03-prefix.md §6) ----
    public bool HasFonts => _fonts is not null;

    [ObservableProperty]
    public partial bool AutoGalgameTemplate { get; set; }

    [ObservableProperty]
    public partial List<FontOption> JapaneseSansOptions { get; set; } = [];

    [ObservableProperty]
    public partial List<FontOption> JapaneseSerifOptions { get; set; } = [];

    [ObservableProperty]
    public partial List<FontOption> ChineseOptions { get; set; } = [];

    [ObservableProperty]
    public partial FontOption? SelectedJapaneseSans { get; set; }

    [ObservableProperty]
    public partial FontOption? SelectedJapaneseSerif { get; set; }

    [ObservableProperty]
    public partial FontOption? SelectedChinese { get; set; }

    [ObservableProperty]
    public partial string FontSummary { get; set; } = string.Empty;

    partial void OnAutoGalgameTemplateChanged(bool value) => Save(s => s with { Fonts = s.Fonts with { AutoGalgameTemplate = value } });

    // ---- Saves (docs/modules/10-saves.md) ----
    [ObservableProperty]
    public partial bool AutoBackupSaves { get; set; }

    partial void OnAutoBackupSavesChanged(bool value) => Save(s => s with { Saves = s.Saves with { AutoBackup = value } });

    public IReadOnlyList<int> KeepSavesOptions { get; } = [5, 10, 20, 50];

    [ObservableProperty]
    public partial int KeepSaves { get; set; }

    partial void OnKeepSavesChanged(int value) => Save(s => value > 0 ? s with { Saves = s.Saves with { KeepAutomatic = value } } : s);

    /// <summary>"Automatic" (Galgame Japanese or Chinese from the title), then every template.</summary>
    [ObservableProperty]
    public partial List<OptionItem> GalgameTemplates { get; set; } = [];

    [ObservableProperty]
    public partial OptionItem? SelectedGalgameTemplate { get; set; }

    partial void OnSelectedGalgameTemplateChanged(OptionItem? value) =>
        Save(s => value is null ? s : s with { Fonts = s.Fonts with { GalgameTemplateId = value.Value as string is { Length: > 0 } id ? id : null } });

    private void SyncGalgameTemplates(AppSettings settings)
    {
        if (_templates is null)
        {
            return;
        }

        var wasSyncing = _syncing;
        _syncing = true;
        try
        {
            GalgameTemplates =
            [
                OptionItem.Localized(string.Empty, "Settings.Fonts.GalgameTemplate.Automatic"),
                .. _templates.All.Where(t => t.Id != Core.Prefixes.PrefixTemplate.DefaultId).Select(ViewModels.Runtime.TemplateText.Option),
            ];
            SelectedGalgameTemplate = GalgameTemplates.FirstOrDefault(o => (string)o.Value == (settings.Fonts.GalgameTemplateId ?? string.Empty))
                                      ?? GalgameTemplates[0];
        }
        finally
        {
            _syncing = wasSyncing;
        }
    }

    partial void OnSelectedJapaneseSansChanged(FontOption? value) =>
        Save(s => value is null ? s : s with { Fonts = s.Fonts with { JapaneseSans = value.Choice } });

    partial void OnSelectedJapaneseSerifChanged(FontOption? value) =>
        Save(s => value is null ? s : s with { Fonts = s.Fonts with { JapaneseSerif = value.Choice } });

    partial void OnSelectedChineseChanged(FontOption? value) =>
        Save(s => value is null ? s : s with { Fonts = s.Fonts with { Chinese = value.Choice } });

    [RelayCommand]
    private async Task ImportFonts()
    {
        if (_fonts is null)
        {
            return;
        }

        var files = await UiShell.PickFilesAsync("Settings.Fonts.Picker");
        if (files.Count == 0)
        {
            return;
        }

        try
        {
            var imported = await _fonts.ImportAsync(files);
            _shell.Success(Format.Text("Settings.Fonts.Imported", ("count", imported.Count)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _shell.Error(ex);
        }

        await LoadFontsAsync();
    }

    [RelayCommand]
    private void OpenFontsFolder()
    {
        if (_fonts is not null)
        {
            Directory.CreateDirectory(_fonts.LibraryDirectory);
            UiShell.OpenFolder(_fonts.LibraryDirectory);
        }
    }

    public async Task LoadFontsAsync()
    {
        if (_fonts is null)
        {
            return;
        }

        var fonts = await _fonts.GetFontsAsync();
        var auto = Core.Fonts.FontService.Resolve(fonts.Select(f => f.Info).ToList(), new FontSettings());
        List<FontOption> Options(Func<Core.Fonts.FontFileInfo, bool> filter, string region, Core.Fonts.FontChoice? automatic) =>
        [
            new(Format.Text("Settings.Fonts.Automatic", ("font", automatic?.Family ?? Localizer.Instance["Settings.Fonts.NoneFound"])), null),
            .. fonts.Where(f => filter(f.Info))
                .Select(f => Core.Fonts.FontService.ChoiceFor(f.Info, region))
                .DistinctBy(c => (c.Path, c.Family))
                .OrderBy(c => c.Family, StringComparer.CurrentCultureIgnoreCase)
                .Select(c => new FontOption(Format.Parenthetical(c.Family, Path.GetFileName(c.Path)), c)),
        ];

        _syncing = true;
        try
        {
            JapaneseSansOptions = Options(f => f.SupportsJapanese, "JP", auto.JapaneseSans);
            JapaneseSerifOptions = Options(f => f.SupportsJapanese, "JP", auto.JapaneseSerif);
            ChineseOptions = Options(f => f.SupportsChinese, "SC", auto.Chinese);
            var configured = _settings.Current.Fonts;
            SelectedJapaneseSans = FontOption.Find(JapaneseSansOptions, configured.JapaneseSans);
            SelectedJapaneseSerif = FontOption.Find(JapaneseSerifOptions, configured.JapaneseSerif);
            SelectedChinese = FontOption.Find(ChineseOptions, configured.Chinese);
            FontSummary = Format.Text("Settings.Fonts.Summary", ("count", fonts.Count), ("library", fonts.Count(f => f.IsInLibrary)));
        }
        finally
        {
            _syncing = false;
        }
    }

    // ---- Installation (docs/modules/04-installation.md) ----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GamesDirectoryText))]
    public partial string? GamesDirectory { get; set; }

    public string GamesDirectoryText => GamesDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games");

    [ObservableProperty]
    public partial bool DeleteArchiveAfterExtract { get; set; }

    partial void OnDeleteArchiveAfterExtractChanged(bool value) => Save(s => s with { Install = s.Install with { DeleteArchiveAfterExtract = value } });

    [RelayCommand]
    private async Task ChooseGamesDirectory()
    {
        if (await UiShell.PickFolderAsync("Settings.Install.GamesDirectory") is { } folder)
        {
            Save(s => s with { Install = s.Install with { GamesDirectory = folder } });
        }
    }

    [RelayCommand]
    private void ResetGamesDirectory() => Save(s => s with { Install = s.Install with { GamesDirectory = null } });

    // ---- Folders of prefixes and runners (Linux, docs/modules/03-prefix.md §2.1) ----
    public bool HasStorage => _storage is not null;

    [ObservableProperty]
    public partial string? PrefixDirectoryText { get; set; }

    [ObservableProperty]
    public partial bool HasPrefixDirectory { get; set; }

    [ObservableProperty]
    public partial string? RunnerDirectoryText { get; set; }

    [ObservableProperty]
    public partial bool HasRunnerDirectory { get; set; }

    /// <summary>Prefixes that are still in an earlier folder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrefixesElsewhereText))]
    public partial int PrefixesElsewhere { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RunnersElsewhereText))]
    public partial int RunnersElsewhere { get; set; }

    public string PrefixesElsewhereText => Format.Text("Settings.Storage.Elsewhere", ("count", PrefixesElsewhere));

    public string RunnersElsewhereText => Format.Text("Settings.Storage.Elsewhere", ("count", RunnersElsewhere));

    [RelayCommand]
    private async Task ChooseStorage(StorageKind kind)
    {
        if (await UiShell.PickFolderAsync($"Settings.Storage.{kind}") is { } folder)
        {
            await UseStorageAsync(kind, folder);
        }
    }

    [RelayCommand]
    private Task ResetStorage(StorageKind kind) => UseStorageAsync(kind, null);

    [RelayCommand]
    private Task MoveStorage(StorageKind kind) => MoveStorageAsync(kind);

    /// <summary>Uses a folder from now on, then asks what to do with what is in the earlier ones.</summary>
    internal async Task UseStorageAsync(StorageKind kind, string? folder)
    {
        if (_storage is null)
        {
            return;
        }

        try
        {
            var root = await _storage.UseAsync(kind, folder);
            await CountElsewhereAsync();
            var count = kind == StorageKind.Prefixes ? PrefixesElsewhere : RunnersElsewhere;
            if (count == 0)
            {
                return;
            }

            _shell.ShowDialog(dialog => new ConfirmDialogViewModel(
                dialog,
                Format.Text($"Settings.Storage.Move.{kind}", ("count", count)),
                Format.Text("Settings.Storage.Move.Message", ("path", root)),
                Localizer.Instance["Settings.Storage.Move"],
                _ => MoveStorageAsync(kind),
                isDanger: false,
                cancelText: Localizer.Instance["Settings.Storage.Leave"]));
        }
        catch (Exception ex) when (ex is Core.Runners.RunnerException or IOException or UnauthorizedAccessException)
        {
            _shell.Error(ex);
        }
    }

    private async Task MoveStorageAsync(StorageKind kind)
    {
        if (_storage is not null)
        {
            // Failures are shown by the task list.
            var task = await _storage.MoveHereAsync(kind);
            await task.Completion;
            await CountElsewhereAsync();
        }
    }

    private async Task CountElsewhereAsync()
    {
        if (_storage is not null)
        {
            PrefixesElsewhere = await _storage.CountElsewhereAsync(StorageKind.Prefixes);
            RunnersElsewhere = await _storage.CountElsewhereAsync(StorageKind.Runners);
        }
    }

    private void SyncStorage()
    {
        if (_storage is not null)
        {
            PrefixDirectoryText = _storage.Root(StorageKind.Prefixes);
            HasPrefixDirectory = !_storage.IsDefault(StorageKind.Prefixes);
            RunnerDirectoryText = _storage.Root(StorageKind.Runners);
            HasRunnerDirectory = !_storage.IsDefault(StorageKind.Runners);
        }
    }

    // ---- Locale Emulator (Windows, docs/modules/03-prefix.md §7.2) ----
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "Bound in XAML.")]
    public bool IsWindows => OperatingSystem.IsWindows();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LocaleEmulatorText))]
    public partial string? LocaleEmulatorPath { get; set; }

    public string LocaleEmulatorText => LocaleEmulatorPath ?? Localizer.Instance["Settings.LocaleEmulator.NotSet"];

    [RelayCommand]
    private async Task ChooseLocaleEmulator()
    {
        if (await UiShell.PickFileAsync("Settings.LocaleEmulator.Picker") is { } file)
        {
            Save(s => s with { LocaleEmulator = s.LocaleEmulator with { Path = file } });
        }
    }

    [RelayCommand]
    private void ClearLocaleEmulator() => Save(s => s with { LocaleEmulator = s.LocaleEmulator with { Path = null } });

    // ---- Steam ----
    public IReadOnlyList<OptionItem> PlaytimeModes { get; }

    [ObservableProperty]
    public partial bool SteamSyncOnStartup { get; set; }

    [ObservableProperty]
    public partial bool SteamAutoImport { get; set; }

    [ObservableProperty]
    public partial OptionItem? SelectedPlaytimeMode { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SteamCustomRootText))]
    public partial string? SteamCustomRoot { get; set; }

    public string SteamCustomRootText => SteamCustomRoot ?? Localizer.Instance["Settings.Steam.CustomRoot.Auto"];

    partial void OnSteamSyncOnStartupChanged(bool value) => Save(s => s with { Steam = s.Steam with { SyncOnStartup = value } });

    partial void OnSteamAutoImportChanged(bool value) => Save(s => s with { Steam = s.Steam with { AutoImportNew = value } });

    partial void OnSelectedPlaytimeModeChanged(OptionItem? value) =>
        Save(s => value?.Value is PlaytimeMode mode ? s with { Steam = s.Steam with { PlaytimeMode = mode } } : s);

    [RelayCommand]
    private async Task ChooseSteamRoot()
    {
        var folder = await UiShell.PickFolderAsync("Steam.ChooseRoot");
        if (folder is not null)
        {
            Save(s => s with { Steam = s.Steam with { CustomRoot = folder } });
        }
    }

    [RelayCommand]
    private void ClearSteamRoot() => Save(s => s with { Steam = s.Steam with { CustomRoot = null } });

    // ---- Metadata ----
    public IReadOnlyList<OptionItem> TitleLanguages { get; }

    public IReadOnlyList<OptionItem> NsfwModes { get; }

    [ObservableProperty]
    public partial bool AutoFetchMetadata { get; set; }

    [ObservableProperty]
    public partial bool AutoAdoptMetadata { get; set; }

    [ObservableProperty]
    public partial OptionItem? SelectedTitleLanguage { get; set; }

    [ObservableProperty]
    public partial OptionItem? SelectedNsfwMode { get; set; }

    // ---- Network (FR-GEN-04) ----
    public IReadOnlyList<OptionItem> ProxyModes { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomProxy), nameof(IsProxyFromEnvironment), nameof(ProxyAddressProblem))]
    [NotifyCanExecuteChangedFor(nameof(TestConnectionCommand))]
    public partial OptionItem? SelectedProxyMode { get; set; }

    /// <summary>Saved only when valid; until then the requests go the system's way.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProxyAddressProblem))]
    [NotifyCanExecuteChangedFor(nameof(TestConnectionCommand))]
    public partial string ProxyAddress { get; set; } = string.Empty;

    public bool IsCustomProxy => SelectedProxyMode?.Value is ProxyMode.Custom;

    /// <summary>On Linux .NET knows only the environment variables, not the desktop's proxy settings.</summary>
    public bool IsProxyFromEnvironment => SelectedProxyMode?.Value is ProxyMode.System && OperatingSystem.IsLinux();

    public bool ProxyAddressProblem => IsCustomProxy && !NetworkProxy.TryParse(ProxyAddress, out _);

    private bool _proxyLoaded;

    partial void OnSelectedProxyModeChanged(OptionItem? value) =>
        Save(s => value?.Value is ProxyMode mode ? s with { Network = s.Network with { Proxy = mode } } : s);

    partial void OnProxyAddressChanged(string value)
    {
        var address = value.Trim();
        if (address.Length == 0 || NetworkProxy.TryParse(address, out _))
        {
            Save(s => s with { Network = s.Network with { ProxyAddress = address.Length == 0 ? null : address } });
        }
    }

    private bool CanTestConnection() => !ProxyAddressProblem;

    /// <summary>GitHub, where Proton, Wine and umu are downloaded from.</summary>
    [RelayCommand(CanExecute = nameof(CanTestConnection))]
    private async Task TestConnection()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            // Any answer will do: GitHub was reached.
            using var request = new HttpRequestMessage(HttpMethod.Head, new Uri("https://github.com/"));
            using var response = await _http.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            _shell.Success(Format.Text("Settings.Network.Test.Done", ("ms", watch.ElapsedMilliseconds)));
        }
        catch (OperationCanceledException)
        {
            _shell.Error(Localizer.Instance["Settings.Network.Test.Failed"], Localizer.Instance["Settings.Network.Test.Timeout"]);
        }
        catch (HttpRequestException ex)
        {
            _shell.Error(Localizer.Instance["Settings.Network.Test.Failed"], ex.InnerException?.Message ?? ex.Message);
        }
    }

    // ---- Credentials (entered by the user; Vintner ships none) ----
    [ObservableProperty]
    public partial string? GitHubToken { get; set; }

    [ObservableProperty]
    public partial string? SteamGridDbKey { get; set; }

    [ObservableProperty]
    public partial string? BangumiToken { get; set; }

    public string CredentialBackend => _credentials.Backend;

    [RelayCommand]
    private async Task SaveCredentials()
    {
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        await _credentials.SetAsync(CredentialNames.GitHubToken, Clean(GitHubToken));
        await _credentials.SetAsync(CredentialNames.SteamGridDbKey, Clean(SteamGridDbKey));
        await _credentials.SetAsync(CredentialNames.BangumiToken, Clean(BangumiToken));
        foreach (var secret in new[] { GitHubToken, SteamGridDbKey, BangumiToken })
        {
            Core.Diagnostics.SecretRedactor.Register(Clean(secret));
        }
        OnPropertyChanged(nameof(CredentialBackend));
        _shell.Success(Localizer.Instance["Common.Saved"]);
    }

    [RelayCommand]
    private static void OpenUrl(string url) => UiShell.OpenUrl(url);

    /// <summary>Looks up every game that has no metadata yet (FR-META-09).</summary>
    [RelayCommand]
    private async Task FetchMissingMetadata()
    {
        var games = await _library.GetAllAsync();
        var missing = games.Where(g => g.MetadataStatus is MetadataStatus.None or MetadataStatus.NotFound).ToList();
        foreach (var game in missing)
        {
            _metadata.EnqueueAutoMatch(game);
        }

        _shell.Info(Format.Text("Settings.Metadata.FetchQueued", ("count", missing.Count)));
    }

    partial void OnAutoFetchMetadataChanged(bool value) => Save(s => s with { Metadata = s.Metadata with { AutoFetch = value } });

    partial void OnAutoAdoptMetadataChanged(bool value) => Save(s => s with { Metadata = s.Metadata with { AutoAdopt = value } });

    partial void OnSelectedTitleLanguageChanged(OptionItem? value) =>
        Save(s => value?.Value is TitleLanguage language ? s with { Metadata = s.Metadata with { TitleLanguage = language } } : s);

    partial void OnSelectedNsfwModeChanged(OptionItem? value) =>
        Save(s => value?.Value is NsfwMode mode ? s with { Metadata = s.Metadata with { Nsfw = mode } } : s);

    private void LoadCredentials()
    {
        GitHubToken = _credentials.GetValue(CredentialNames.GitHubToken);
        SteamGridDbKey = _credentials.GetValue(CredentialNames.SteamGridDbKey);
        BangumiToken = _credentials.GetValue(CredentialNames.BangumiToken);
    }

    [ObservableProperty]
    public partial string? LaunchError { get; set; }

    public bool IsCustomAccent => SelectedAccent?.Value is AccentMode.Custom;

    public string Version { get; } =
        typeof(SettingsPageViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .Split('+')[0] ?? "0.0.0";

    /// <summary>With the commit it was built from: test builds share a version number.</summary>
    public string VersionText
    {
        get
        {
            var hash = Core.Diagnostics.SystemInfo.VersionOf(typeof(SettingsPageViewModel).Assembly).Split('+').ElementAtOrDefault(1);
            return hash is null
                ? Format.Text("Settings.About.VersionText", ("version", Version))
                : Format.Text("Settings.About.VersionBuild", ("version", Version), ("build", hash[..Math.Min(7, hash.Length)]));
        }
    }

    /// <summary>What a bug report needs to name; no paths and no personal data.</summary>
    public string SystemSummary { get; } = Core.Diagnostics.SystemInfo.Summary();

    [RelayCommand]
    private async Task CopySystemInfo()
    {
        await UiShell.CopyAsync(SystemSummary);
        _shell.Success(Localizer.Instance["Settings.About.CopySystem.Done"]);
    }

#if DEBUG
    public static bool IsDeveloperMode => true;
#else
    public static bool IsDeveloperMode => false;
#endif

    partial void OnSelectedLanguageChanged(OptionItem? value) =>
        Save(s => value?.Value is string language ? s with { Language = language } : s);

    partial void OnSelectedThemeChanged(OptionItem? value) =>
        Save(s => value?.Value is ThemeMode theme ? s with { Appearance = s.Appearance with { Theme = theme } } : s);

    partial void OnSelectedAccentChanged(OptionItem? value) =>
        Save(s => value?.Value is AccentMode accent ? s with { Appearance = s.Appearance with { Accent = accent } } : s);

    partial void OnCustomAccentColorChanged(string? value)
    {
        if (RgbColor.TryParseHex(value, out var color))
        {
            Save(s => s with { Appearance = s.Appearance with { CustomAccentColor = color.ToHex() } });
        }
    }

    partial void OnReduceMotionChanged(bool value) =>
        Save(s => s with { Appearance = s.Appearance with { ReduceMotion = value } });

    // ---- System ----
    [ObservableProperty]
    public partial bool StartWithSystem { get; set; }

    // The user can also change it in the system, so it is read again each time the page opens.
    public override void OnActivated()
    {
        StartWithSystem = _autostart.IsEnabled;
        OnPropertyChanged(nameof(TrayAvailable));
    }

    /// <summary>Closing the window keeps Vintner in the tray (only while there is one).</summary>
    [ObservableProperty]
    public partial bool CloseToTray { get; set; }

    partial void OnCloseToTrayChanged(bool value) => Save(s => s with { Tray = s.Tray with { CloseToTray = value, CloseAsked = true } });

    /// <summary>The desktop has a tray right now; without one, closing the window quits.</summary>
    public bool TrayAvailable => _tray.IsAvailable;

    partial void OnStartWithSystemChanged(bool value)
    {
        if (value == _autostart.IsEnabled)
        {
            return;
        }

        try
        {
            _autostart.SetEnabled(value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _shell.Error(ex);

            // Posted: the switch ignores changes while it is reporting its own.
            Dispatcher.UIThread.Post(() => StartWithSystem = _autostart.IsEnabled);
        }
    }

    private bool _launchLoaded; // once, see SyncFrom

    partial void OnGlobalCommandTemplateChanged(string? value) => SaveLaunchDefaults();

    partial void OnGlobalExtraArgumentsChanged(string? value) => SaveLaunchDefaults();

    /// <summary>Saves the global launch options as they are typed; while they do not parse (an open quote) the last valid ones stay.</summary>
    private void SaveLaunchDefaults()
    {
        try
        {
            ShellWords.Split(GlobalCommandTemplate);
            ShellWords.Split(GlobalExtraArguments);
        }
        catch (FormatException ex)
        {
            LaunchError = Format.Text("Launch.Error.InvalidArguments", ("detail", ex.Message));
            return;
        }

        LaunchError = null;
        var template = string.IsNullOrWhiteSpace(GlobalCommandTemplate) ? null : GlobalCommandTemplate.Trim();
        var arguments = string.IsNullOrWhiteSpace(GlobalExtraArguments) ? null : GlobalExtraArguments.Trim();
        Save(s => s with { Launch = s.Launch with { CommandTemplate = template, ExtraArguments = arguments } });
    }

    [RelayCommand]
    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Services.UiShell.OpenFolder(path);
    }

    /// <summary>The first-run wizard should be shown again (developer page).</summary>
    public event EventHandler? OnboardingRequested;

    [RelayCommand]
    private void ShowOnboarding() => OnboardingRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void RunDemoTask() => _tasks.Enqueue(new BackgroundTaskRequest
    {
        Title = LocalizableText.Of("Task.Demo.Title"),
        Locks = ["demo"],
        Work = async context =>
        {
            const int total = 10;
            for (var i = 1; i <= total; i++)
            {
                context.ReportProgress((double)(i - 1) / total, LocalizableText.Of("Task.Demo.Step", ("current", i), ("total", total)));
                context.Log($"Demo step {i}/{total}");
                await Task.Delay(600, context.CancellationToken);
            }
        },
    });

    [RelayCommand]
    private void RunFailingDemoTask() => _tasks.Enqueue(new BackgroundTaskRequest
    {
        Title = LocalizableText.Of("Task.DemoFailing.Title"),
        Work = async context =>
        {
            context.ReportProgress(null);
            context.Log("Doing something that will fail...");
            await Task.Delay(1500, context.CancellationToken);
            throw new InvalidOperationException("This failure is intentional (demo).");
        },
    });

    private void SyncFrom(AppSettings settings)
    {
        _syncing = true;
        try
        {
            SelectedLanguage = Languages.FirstOrDefault(o => string.Equals((string)o.Value, settings.Language, StringComparison.OrdinalIgnoreCase))
                               ?? Languages[0];
            SelectedTheme = Themes.First(o => (ThemeMode)o.Value == settings.Appearance.Theme);
            SelectedAccent = Accents.First(o => (AccentMode)o.Value == settings.Appearance.Accent);
            CustomAccentColor = settings.Appearance.CustomAccentColor ?? AccentPalette.Brand.ToHex();
            ReduceMotion = settings.Appearance.ReduceMotion;
            CloseToTray = settings.Tray.CloseToTray;
            if (!_launchLoaded)
            {
                _launchLoaded = true;
                GlobalCommandTemplate = settings.Launch.CommandTemplate;
                GlobalExtraArguments = settings.Launch.ExtraArguments;
            }

            AutoFetchMetadata = settings.Metadata.AutoFetch;
            AutoAdoptMetadata = settings.Metadata.AutoAdopt;
            SelectedTitleLanguage = TitleLanguages.First(o => (TitleLanguage)o.Value == settings.Metadata.TitleLanguage);
            SelectedNsfwMode = NsfwModes.First(o => (NsfwMode)o.Value == settings.Metadata.Nsfw);
            SteamSyncOnStartup = settings.Steam.SyncOnStartup;
            SteamAutoImport = settings.Steam.AutoImportNew;
            SelectedPlaytimeMode = PlaytimeModes.FirstOrDefault(o => (PlaytimeMode)o.Value == settings.Steam.PlaytimeMode) ?? PlaytimeModes[^1];
            SteamCustomRoot = settings.Steam.CustomRoot;
            AutoBackupSaves = settings.Saves.AutoBackup;
            KeepSaves = settings.Saves.KeepAutomatic;
            AutoGalgameTemplate = settings.Fonts.AutoGalgameTemplate;
            SyncGalgameTemplates(settings);
            VerboseLogging = settings.Diagnostics.VerboseLogging;
            // Loaded once: change notifications of earlier saves must not overwrite what is being typed.
            if (!_logTagsLoaded)
            {
                _logTagsLoaded = true;
                LogTags = settings.Diagnostics.LogTags ?? string.Empty;
            }
            SelectedProxyMode = ProxyModes.First(o => (ProxyMode)o.Value == settings.Network.Proxy);
            if (!_proxyLoaded)
            {
                _proxyLoaded = true;
                ProxyAddress = settings.Network.ProxyAddress ?? string.Empty;
            }

            GamesDirectory = settings.Install.GamesDirectory;
            SyncStorage();
            DeleteArchiveAfterExtract = settings.Install.DeleteArchiveAfterExtract;
            LocaleEmulatorPath = settings.LocaleEmulator.Path;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void Save(Func<AppSettings, AppSettings> update)
    {
        if (_syncing)
        {
            return;
        }

        _settings.UpdateAsync(update).Forget();
    }
}

/// <summary>A font choice in the settings; <see cref="Choice"/> null means automatic.</summary>
public sealed record FontOption(string Label, Core.Fonts.FontChoice? Choice)
{
    public override string ToString() => Label;

    public static FontOption Find(IReadOnlyList<FontOption> options, Core.Fonts.FontChoice? choice) =>
        options.FirstOrDefault(o => o.Choice == choice) ?? options[0];
}
