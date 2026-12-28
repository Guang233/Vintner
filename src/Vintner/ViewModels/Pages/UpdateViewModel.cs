using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Vintner.Core.Localization;
using Vintner.Core.Settings;
using Vintner.Core.Updates;
using Vintner.Localization;
using Vintner.Services;

namespace Vintner.ViewModels.Pages;

/// <summary>Whether there is a newer Vintner: the first rows of the about page, and a notification once per version.</summary>
public sealed partial class UpdateViewModel : ViewModelBase
{
    private readonly UpdateService _updates;
    private readonly ISettingsService _settings;
    private readonly UiShell _shell;
    private readonly ILogger<UpdateViewModel> _logger;
    private DispatcherTimer? _timer;
    private string? _failure;

    public UpdateViewModel(UpdateService updates, ISettingsService settings, UiShell shell, ILogger<UpdateViewModel> logger)
    {
        _updates = updates;
        _settings = settings;
        _shell = shell;
        _logger = logger;
        settings.Changed += (_, _) => Dispatcher.UIThread.Post(Refresh);
        Localizer.Instance.CultureChanged += (_, _) => Refresh();
    }

    /// <summary>The user wants to see the about page.</summary>
    public event EventHandler? ShowRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate), nameof(HasNotes), nameof(Notes), nameof(Title), nameof(Status))]
    public partial AvailableUpdate? Available { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    public partial bool IsChecking { get; private set; }

    public bool HasUpdate => Available is not null;

    public string Title => Available is { } update
        ? Format.Text("Updates.Available", ("version", update.Version.ToString()))
        : Localizer.Instance["Updates.Title"];

    public string Status
    {
        get
        {
            if (IsChecking)
            {
                return Localizer.Instance["Updates.Checking"];
            }

            if (_failure is not null)
            {
                return Format.Text("Updates.Failed", ("reason", _failure));
            }

            if (Available is { } update)
            {
                return update.PublishedAt is { } published
                    ? Format.Text("Updates.Available.Hint", ("date", published.ToLocalTime().ToString("d", Localizer.Instance.Culture)))
                    : Localizer.Instance["Updates.Available.HintNoDate"];
            }

            return _settings.Current.Updates.LastCheckedAt is { } last
                ? Format.Text("Updates.UpToDate", ("time", Format.DateTime(last)))
                : Localizer.Instance["Updates.Never"];
        }
    }

    public string Notes => ReleaseNotes.ToText(Available?.Notes, Localizer.Instance.Culture.Name);

    public bool HasNotes => Notes.Length > 0;

    public bool CheckAutomatically
    {
        get => _settings.Current.Updates.CheckAutomatically;
        set
        {
            if (value != CheckAutomatically)
            {
                _settings.UpdateAsync(s => s with { Updates = s.Updates with { CheckAutomatically = value } }).Forget();
            }
        }
    }

    private bool CanCheck => !IsChecking;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private Task Check() => CheckAsync(byUser: true);

    [RelayCommand]
    private void Download()
    {
        if (Available is { } update)
        {
            UiShell.OpenUrl(update.Page.AbsoluteUri);
        }
    }

    /// <summary>
    /// Checks in the background from now on: shortly after the window is there, and while Vintner
    /// keeps running. In the tray it waits with the notification until the window is opened.
    /// </summary>
    public void Start(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        async void Look() => await LookAsync(window);
        window.Opened += (_, _) => DispatcherTimer.RunOnce(Look, TimeSpan.FromSeconds(5));
        _timer = new DispatcherTimer(TimeSpan.FromMinutes(30), DispatcherPriority.Background, (_, _) => Look());
        _timer.Start();
    }

    internal async Task LookAsync(Window window)
    {
        if (!_settings.Current.OnboardingCompleted || IsChecking)
        {
            return;
        }

        try
        {
            if (_updates.IsDue)
            {
                await CheckAsync(byUser: false);
            }
            else
            {
                Available ??= await _updates.RecallAsync();
            }

            await NotifyAsync(window);
        }
        catch (Exception ex)
        {
            LogFailed(ex);
        }
    }

    private async Task NotifyAsync(Window window)
    {
        var updates = _settings.Current.Updates;
        if (Available is not { } update || !updates.CheckAutomatically || updates.NotifiedVersion == update.Tag || !window.IsVisible)
        {
            return;
        }

        await _settings.UpdateAsync(s => s with { Updates = s.Updates with { NotifiedVersion = update.Tag } });
        _shell.Info(Title, null, Localizer.Instance["Updates.View"], () => ShowRequested?.Invoke(this, EventArgs.Empty));
    }

    private async Task CheckAsync(bool byUser)
    {
        IsChecking = true;
        string? failure = null;
        try
        {
            Available = await _updates.CheckAsync();
        }
        catch (Exception ex)
        {
            LogFailed(ex);
            failure = !byUser ? null
                : (ex as IHasUserMessage)?.UserMessage is { } message ? Localizer.Instance.Format(message)
                : Localizer.Instance["Updates.Failed.Network"];
        }
        finally
        {
            _failure = failure;
            IsChecking = false;
            Refresh();
        }
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Notes));
        OnPropertyChanged(nameof(HasNotes));
        OnPropertyChanged(nameof(CheckAutomatically));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not check for updates of Vintner")]
    private partial void LogFailed(Exception exception);
}
