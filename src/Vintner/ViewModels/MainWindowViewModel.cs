using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vintner.Core.Settings;
using Vintner.Services;
using Vintner.Services.Shell;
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
        ToastManager toastManager,
        DialogManager dialogManager,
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
            runtime.ShowRequested += (_, _) => ActivePage = runtime;
            actions.RunnerDownloadsRequested += (_, _) =>
            {
                runtime.SelectedTab = RuntimePageViewModel.DownloadsTab;
                ActivePage = runtime;
            };
        }

        Pages.Add(settingsPage);
        ActivePage = library;

        // Notifications lead to a game from every page.
        actions.DetailsRequested += (_, _) => ActivePage = library;
        actions.LogsRequested += (_, _) => ActivePage = library;
        actions.SavesRequested += (_, _) => ActivePage = library;
        actions.RuntimeRequested += (_, _) => ActivePage = library;
        actions.LaunchSettingsRequested += (_, _) => ActivePage = library;
        onboarding.Finished += (_, result) =>
        {
            Onboarding = null;
            ActivePage = result.OpenSettings ? settingsPage : library;
        };
        settingsPage.OnboardingRequested += (_, _) =>
        {
            onboarding.Restart();
            Onboarding = onboarding;
        };
        settingsPage.Updates.ShowRequested += (_, _) =>
        {
            settingsPage.ShowCategory("about");
            ActivePage = settingsPage;
        };
        ShowOnboardingIfNewAsync(settings, libraryService, onboarding).Forget();

        _settings = settings;
        _collapsedByUser = settings.Current.Appearance.SidebarCollapsed;
        Tasks = tasks;
        ToastManager = toastManager;
        DialogManager = dialogManager;
    }

    private readonly ISettingsService _settings;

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

    public ToastManager ToastManager { get; }

    public DialogManager DialogManager { get; }

    /// <summary>Below this window width the sidebar shows icons only, whatever the user chose.</summary>
    public const double NarrowWidth = 1000;

    private bool _collapsedByUser;
    private bool _expandedWhileNarrow;

    /// <summary>The window is narrower than <see cref="NarrowWidth"/>; set by the window.</summary>
    public bool IsNarrow
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            _expandedWhileNarrow = false;
            OnSidebarChanged();
        }
    }

    /// <summary>
    /// The sidebar shows icons only: the user's saved choice, or because the window is narrow
    /// (then the toggle expands it until the window is resized past the threshold).
    /// </summary>
    public bool IsSidebarCollapsed => IsNarrow ? !_expandedWhileNarrow : _collapsedByUser;

    public Material.Icons.MaterialIconKind SidebarToggleIcon =>
        IsSidebarCollapsed ? Material.Icons.MaterialIconKind.Menu : Material.Icons.MaterialIconKind.MenuOpen;

    [RelayCommand]
    private void ToggleSidebar()
    {
        if (IsNarrow)
        {
            _expandedWhileNarrow = !_expandedWhileNarrow;
        }
        else
        {
            _collapsedByUser = !_collapsedByUser;
            var collapsed = _collapsedByUser;
            _settings.UpdateAsync(s => s with { Appearance = s.Appearance with { SidebarCollapsed = collapsed } }).Forget();
        }

        OnSidebarChanged();
    }

    private void OnSidebarChanged()
    {
        OnPropertyChanged(nameof(IsSidebarCollapsed));
        OnPropertyChanged(nameof(SidebarToggleIcon));
    }

    /// <summary>Position of the active page in the sidebar; the page switch moves according to it.</summary>
    public int ActivePageIndex => Pages.IndexOf(ActivePage);

    partial void OnActivePageChanged(PageViewModel oldValue, PageViewModel newValue)
    {
        oldValue?.OnDeactivated();
        newValue.OnActivated();
        OnPropertyChanged(nameof(ActivePageIndex));
    }

}
