using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Fonts;
using Vintner.Core.Net;
using Vintner.Core.Runners;
using Vintner.Core.Settings;
using Vintner.Localization;
using Vintner.Services;
using Vintner.ViewModels.Pages;
using Vintner.ViewModels.Tasks;

namespace Vintner.ViewModels;

public enum OnboardingStep
{
    Welcome,
    Appearance,
    Steam,
    Runtime,
    Metadata,
    Done,
}

/// <summary>A dot of the wizard's step indicator: done, current or still to come.</summary>
public sealed record StepDot(bool IsDone, bool IsCurrent);

/// <param name="OpenSettings">The user chose to fill in metadata credentials now.</param>
public sealed record OnboardingResult(bool OpenSettings);

/// <summary>
/// First-run wizard (docs/06-ui-design.md §4.12). Every step can be skipped; choices are
/// applied immediately through the same view models as the Settings and Steam pages.
/// </summary>
public sealed partial class OnboardingViewModel : ViewModelBase
{
    private readonly ISettingsService _settings;
    private readonly RunnerService? _runners;
    private readonly RunnerInstaller? _installer;
    private readonly FontService? _fonts;
    private ReleaseInfo? _release;
    private bool _runtimeLoaded;

    public OnboardingViewModel(SettingsPageViewModel settingsPage, SteamPageViewModel steam, ISettingsService settings, IServiceProvider services)
    {
        Settings = settingsPage;
        Steam = steam;
        _settings = settings;
        _runners = services.GetService<RunnerService>();
        _installer = services.GetService<RunnerInstaller>();
        _fonts = services.GetService<FontService>();
        Steps = Enum.GetValues<OnboardingStep>().Where(s => s != OnboardingStep.Runtime || _runners is not null).ToList();
        Recommended = RunnerRecommendation.Recommended(RunnerSources.All, RunnerRecommendation.ReadOsRelease());
        Localizer.Instance.CultureChanged += (_, _) => OnPropertyChanged(string.Empty);
        Steam.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SteamPageViewModel.IsFound) or nameof(SteamPageViewModel.NotImportedCount) or nameof(SteamPageViewModel.IsBusy))
            {
                OnPropertyChanged(nameof(SteamText));
            }
        };
    }

    public SettingsPageViewModel Settings { get; }

    public SteamPageViewModel Steam { get; }

    public IReadOnlyList<OnboardingStep> Steps { get; }

    public event EventHandler<OnboardingResult>? Finished;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Step), nameof(IsWelcome), nameof(IsAppearance), nameof(IsSteam), nameof(IsRuntime), nameof(IsMetadata), nameof(IsDone),
        nameof(CanGoBack), nameof(IsLast), nameof(ProgressText), nameof(Progress), nameof(Dots))]
    public partial int StepIndex { get; set; }

    /// <summary>The step indicator above the card (Figma "Onboarding"): the current step is a pill.</summary>
    public IReadOnlyList<StepDot> Dots => Steps.Select((_, i) => new StepDot(i < StepIndex, i == StepIndex)).ToList();

    public OnboardingStep Step => Steps[StepIndex];

    public bool IsWelcome => Step == OnboardingStep.Welcome;

    public bool IsAppearance => Step == OnboardingStep.Appearance;

    public bool IsSteam => Step == OnboardingStep.Steam;

    public bool IsRuntime => Step == OnboardingStep.Runtime;

    public bool IsMetadata => Step == OnboardingStep.Metadata;

    public bool IsDone => Step == OnboardingStep.Done;

    public bool CanGoBack => StepIndex > 0;

    public bool IsLast => StepIndex == Steps.Count - 1;

    public string ProgressText => Format.Text("Onboarding.Progress", ("step", StepIndex + 1), ("count", Steps.Count));

    public double Progress => (StepIndex + 1) * 100.0 / Steps.Count;

    // ---- Runtime (Linux) ----
    public RunnerSource? Recommended { get; }

    public string RecommendedName => Recommended?.Family ?? string.Empty;

    [ObservableProperty]
    public partial string RunnersText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDownload))]
    public partial bool HasProton { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDownload))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial string? LatestVersion { get; set; }

    [ObservableProperty]
    public partial string? RuntimeError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDownload))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial TaskItemViewModel? DownloadTask { get; set; }

    /// <summary>Offered when no Proton is installed yet and a release was found.</summary>
    public bool ShowDownload => !HasProton && DownloadTask is null;

    [ObservableProperty]
    public partial string FontsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasCjkFonts { get; set; } = true;

    partial void OnStepIndexChanged(int value)
    {
        if (Step == OnboardingStep.Runtime && !_runtimeLoaded)
        {
            _runtimeLoaded = true;
            LoadRuntimeAsync().Forget();
        }
    }

    /// <summary>Back to the first step, to show the wizard once more.</summary>
    public void Restart()
    {
        _runtimeLoaded = false;
        StepIndex = 0;
    }

    [RelayCommand]
    private void Next()
    {
        if (!IsLast)
        {
            StepIndex++;
        }
    }

    [RelayCommand]
    private void Back()
    {
        if (CanGoBack)
        {
            StepIndex--;
        }
    }

    /// <summary>Ends the wizard from any step.</summary>
    [RelayCommand]
    private Task Skip() => FinishAsync(openSettings: false);

    [RelayCommand]
    private Task Finish() => FinishAsync(openSettings: false);

    [RelayCommand]
    private Task FillInCredentials() => FinishAsync(openSettings: true);

    private bool CanDownload() => LatestVersion is not null && DownloadTask is null && _installer is not null;

    [RelayCommand(CanExecute = nameof(CanDownload))]
    private void Download()
    {
        if (Recommended is null || _release is null || _installer is null)
        {
            return;
        }

        var variant = Recommended.RecommendedVariant(RunnerSources.SupportsX86V3) ?? Recommended.Variants[0];
        DownloadTask = new TaskItemViewModel(_installer.EnqueueInstall(Recommended, _release, variant.Id));
        if (_runners?.Umu() is { Origin: ToolOrigin.Missing })
        {
            _installer.EnqueueInstallUmu();
        }
    }

    private async Task FinishAsync(bool openSettings)
    {
        await _settings.UpdateAsync(s => s with { OnboardingCompleted = true });
        Finished?.Invoke(this, new OnboardingResult(openSettings));
    }

    private async Task LoadRuntimeAsync()
    {
        if (_runners is null)
        {
            return;
        }

        var runners = _runners.Refresh();
        HasProton = runners.Any(r => r.Type == RunnerType.Proton);
        RunnersText = runners.Count == 0
            ? Localizer.Instance["Onboarding.Runtime.None"]
            : string.Join(", ", runners.Select(r => r.DisplayName).Take(4)) + (runners.Count > 4 ? " …" : string.Empty);

        if (_fonts is not null)
        {
            var choices = await _fonts.GetChoicesAsync();
            HasCjkFonts = choices.JapaneseSans is not null || choices.Chinese is not null;
            FontsText = HasCjkFonts
                ? string.Join(", ", new[] { choices.JapaneseSans?.Family, choices.Chinese?.Family }.Where(f => f is not null).Distinct())
                : Localizer.Instance["Onboarding.Fonts.None"];
        }

        if (HasProton || Recommended is null)
        {
            return;
        }

        try
        {
            var releases = await _runners.GetReleasesAsync(Recommended);
            _release = releases.Count > 0 ? releases[0] : null;
            LatestVersion = _release?.Tag;
        }
        catch (Exception ex) when (ex is HttpRequestException or RunnerException or TaskCanceledException or IOException or System.Text.Json.JsonException)
        {
            RuntimeError = Localizer.Instance["Onboarding.Runtime.Offline"];
        }
    }

    /// <summary>For the Steam step: "found N games".</summary>
    public string SteamText => Steam.IsFound
        ? Format.Text("Onboarding.Steam.Found", ("count", Steam.NotImportedCount.ToString("N0", CultureInfo.CurrentCulture)))
        : Localizer.Instance["Onboarding.Steam.NotFound"];
}
