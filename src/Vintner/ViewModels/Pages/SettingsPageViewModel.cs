using System.Reflection;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using Vintner.Core.Appearance;
using Vintner.Core.Launching;
using Vintner.Core.Localization;
using Vintner.Core.Platform;
using Vintner.Core.Settings;
using Vintner.Core.Tasks;
using Vintner.Localization;

namespace Vintner.ViewModels.Pages;

public sealed partial class SettingsPageViewModel : PageViewModel
{
    private readonly ISettingsService _settings;
    private readonly ITaskQueue _tasks;
    private bool _syncing;

    public SettingsPageViewModel(ISettingsService settings, ITaskQueue tasks, IAppPaths paths)
        : base("Nav.Settings", MaterialIconKind.Cog)
    {
        _settings = settings;
        _tasks = tasks;
        Paths = paths;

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
            foreach (var option in Languages.Concat(Themes).Concat(Accents).Concat(Backgrounds))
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

    /// <summary>User's own GitHub token (optional, raises the API rate limit).</summary>
    [ObservableProperty]
    public partial string? GitHubToken { get; set; }

    [RelayCommand]
    private async Task SaveNetwork()
    {
        var token = string.IsNullOrWhiteSpace(GitHubToken) ? null : GitHubToken.Trim();
        await _settings.UpdateAsync(s => s with { Network = s.Network with { GitHubToken = token } });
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
            GitHubToken = settings.Network.GitHubToken;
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
