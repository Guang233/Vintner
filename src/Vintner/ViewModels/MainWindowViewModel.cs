using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using SukiUI.Dialogs;
using SukiUI.Enums;
using SukiUI.Toasts;
using Vintner.Core.Settings;
using Vintner.Services;
using Vintner.ViewModels.Library;
using Vintner.ViewModels.Pages;
using Vintner.ViewModels.Runtime;
using Vintner.ViewModels.Tasks;

namespace Vintner.ViewModels;

public sealed partial class MainWindowViewModel : ViewModelBase
{
    public MainWindowViewModel(
        LibraryPageViewModel library,
        StatsPageViewModel stats,
        SteamPageViewModel steam,
        SettingsPageViewModel settingsPage,
        TaskPanelViewModel tasks,
        ISukiToastManager toastManager,
        ISukiDialogManager dialogManager,
        ISettingsService settings,
        GameActions actions,
        Core.Library.LibraryService libraryService,
        OnboardingViewModel onboarding,
        RuntimePageViewModel? runtime = null)
    {
        Pages = [library, stats, steam];
        if (runtime is not null)
        {
            Pages.Add(runtime);
        }

        Pages.Add(settingsPage);
        ActivePage = library;
        actions.DetailsRequested += (_, _) => ActivePage = library;
        onboarding.Finished += (_, result) =>
        {
            Onboarding = null;
            ActivePage = result.OpenSettings ? settingsPage : library;
        };
        ShowOnboardingIfNewAsync(settings, libraryService, onboarding).Forget();

        Tasks = tasks;
        ToastManager = toastManager;
        DialogManager = dialogManager;

        ApplyWindowSettings(settings.Current.Appearance);
        settings.Changed += (_, s) => Dispatcher.UIThread.Post(() => ApplyWindowSettings(s.Appearance));
    }

    public ObservableCollection<PageViewModel> Pages { get; }

    [ObservableProperty]
    public partial PageViewModel ActivePage { get; set; }

    public TaskPanelViewModel Tasks { get; }

    /// <summary>The first-run wizard, while it is shown.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOnboarding))]
    public partial OnboardingViewModel? Onboarding { get; set; }

    public bool HasOnboarding => Onboarding is not null;

    /// <summary>Only new users see the wizard: existing users (with games) are marked as done.</summary>
    private async Task ShowOnboardingIfNewAsync(ISettingsService settings, Core.Library.LibraryService library, OnboardingViewModel onboarding)
    {
        if (settings.Current.OnboardingCompleted)
        {
            return;
        }

        if ((await library.GetAllAsync()).Count > 0)
        {
            await settings.UpdateAsync(s => s with { OnboardingCompleted = true });
            return;
        }

        Onboarding = onboarding;
    }

    public ISukiToastManager ToastManager { get; }

    public ISukiDialogManager DialogManager { get; }

    [ObservableProperty]
    public partial SukiBackgroundStyle BackgroundStyle { get; set; }

    [ObservableProperty]
    public partial bool BackgroundAnimationEnabled { get; set; }

    [ObservableProperty]
    public partial bool BackgroundTransitionsEnabled { get; set; }

    partial void OnActivePageChanged(PageViewModel oldValue, PageViewModel newValue)
    {
        oldValue?.OnDeactivated();
        newValue.OnActivated();
    }

    private void ApplyWindowSettings(AppearanceSettings appearance)
    {
        BackgroundStyle = appearance.Background switch
        {
            Core.Settings.BackgroundStyle.Gradient => SukiBackgroundStyle.Gradient,
            Core.Settings.BackgroundStyle.GradientDarker => SukiBackgroundStyle.GradientDarker,
            Core.Settings.BackgroundStyle.Flat => SukiBackgroundStyle.Flat,
            Core.Settings.BackgroundStyle.Bubble => SukiBackgroundStyle.Bubble,
            _ => SukiBackgroundStyle.GradientSoft,
        };
        BackgroundAnimationEnabled = !appearance.ReduceMotion;
        BackgroundTransitionsEnabled = !appearance.ReduceMotion;
    }
}
