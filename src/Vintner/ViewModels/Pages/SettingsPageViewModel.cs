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
using Vintner.Core.Platform;
using Vintner.Core.Settings;
using Vintner.Core.Tasks;
using Vintner.Localization;
using Vintner.Services;

namespace Vintner.ViewModels.Pages;

public sealed partial class SettingsPageViewModel : PageViewModel
{
    private readonly ISettingsService _settings;
    private readonly ITaskQueue _tasks;
    private readonly ICredentialStore _credentials;
    private readonly MetadataService _metadata;
    private readonly LibraryService _library;
    private readonly UiShell _shell;
    private bool _syncing;

    public SettingsPageViewModel(
        ISettingsService settings,
        ITaskQueue tasks,
        IAppPaths paths,
        ICredentialStore credentials,
        MetadataService metadata,
        LibraryService library,
        UiShell shell)
        : base("Nav.Settings", MaterialIconKind.Cog)
    {
        _settings = settings;
        _tasks = tasks;
        _credentials = credentials;
        _metadata = metadata;
        _library = library;
        _shell = shell;
        Paths = paths;
        TitleLanguages = Enum.GetValues<TitleLanguage>().Select(v => OptionItem.Localized(v, $"Settings.TitleLanguage.{v}")).ToList();
        NsfwModes = Enum.GetValues<NsfwMode>().Select(v => OptionItem.Localized(v, $"Settings.Nsfw.{v}")).ToList();
        PlaytimeModes = Enum.GetValues<PlaytimeMode>().Where(m => m != PlaytimeMode.Inherit)
            .Select(v => OptionItem.Localized(v, $"Playtime.Mode.{v}")).ToList();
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
        Backgrounds = Enum.GetValues<BackgroundStyle>().Select(v => OptionItem.Localized(v, $"Settings.Background.{v}")).ToList();

        SyncFrom(settings.Current);
        settings.Changed += (_, s) => Dispatcher.UIThread.Post(() => SyncFrom(s));
        Localizer.Instance.CultureChanged += (_, _) =>
        {
            foreach (var option in Languages.Concat(Themes).Concat(Accents).Concat(Backgrounds).Concat(TitleLanguages).Concat(NsfwModes).Concat(PlaytimeModes))
            {
                option.RefreshLabel();
            }
        };
    }

    public IAppPaths Paths { get; }

    public IReadOnlyList<OptionItem> Languages { get; }

    public IReadOnlyList<OptionItem> Themes { get; }

    public IReadOnlyList<OptionItem> Accents { get; }

    public IReadOnlyList<OptionItem> Backgrounds { get; }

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
    public partial OptionItem? SelectedBackground { get; set; }

    [ObservableProperty]
    public partial bool ReduceMotion { get; set; }

    [ObservableProperty]
    public partial string? GlobalCommandTemplate { get; set; }

    [ObservableProperty]
    public partial string? GlobalExtraArguments { get; set; }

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

    partial void OnSelectedBackgroundChanged(OptionItem? value) =>
        Save(s => value?.Value is BackgroundStyle style ? s with { Appearance = s.Appearance with { Background = style } } : s);

    partial void OnReduceMotionChanged(bool value) =>
        Save(s => s with { Appearance = s.Appearance with { ReduceMotion = value } });

    [RelayCommand]
    private async Task SaveLaunchDefaults()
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
        await _settings.UpdateAsync(s => s with
        {
            Launch = s.Launch with
            {
                CommandTemplate = string.IsNullOrWhiteSpace(GlobalCommandTemplate) ? null : GlobalCommandTemplate.Trim(),
                ExtraArguments = string.IsNullOrWhiteSpace(GlobalExtraArguments) ? null : GlobalExtraArguments.Trim(),
            },
        });
    }

    [RelayCommand]
    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Services.UiShell.OpenFolder(path);
    }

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
            SelectedBackground = Backgrounds.First(o => (BackgroundStyle)o.Value == settings.Appearance.Background);
            CustomAccentColor = settings.Appearance.CustomAccentColor ?? AccentPalette.Brand.ToHex();
            ReduceMotion = settings.Appearance.ReduceMotion;
            GlobalCommandTemplate = settings.Launch.CommandTemplate;
            GlobalExtraArguments = settings.Launch.ExtraArguments;
            AutoFetchMetadata = settings.Metadata.AutoFetch;
            AutoAdoptMetadata = settings.Metadata.AutoAdopt;
            SelectedTitleLanguage = TitleLanguages.First(o => (TitleLanguage)o.Value == settings.Metadata.TitleLanguage);
            SelectedNsfwMode = NsfwModes.First(o => (NsfwMode)o.Value == settings.Metadata.Nsfw);
            SteamSyncOnStartup = settings.Steam.SyncOnStartup;
            SteamAutoImport = settings.Steam.AutoImportNew;
            SelectedPlaytimeMode = PlaytimeModes.FirstOrDefault(o => (PlaytimeMode)o.Value == settings.Steam.PlaytimeMode) ?? PlaytimeModes[^1];
            SteamCustomRoot = settings.Steam.CustomRoot;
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

        _ = _settings.UpdateAsync(update);
    }
}
