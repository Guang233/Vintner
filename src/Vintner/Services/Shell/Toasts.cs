using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Vintner.Services.Shell;

public enum ToastKind
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>A button on a toast. The first action is shown on the compact toast, all of them when it is expanded.</summary>
public sealed record ToastAction(string Label, Action Run);

/// <summary>An action as laid out on an expanded toast; the first one is the primary button.</summary>
public sealed record ToastActionItem(ToastAction Action, bool IsPrimary);

/// <summary>
/// One toast (Figma "Toast"): a glyph, a title, an optional detail line and actions. Warnings
/// and errors with more to say expand when clicked; other toasts are dismissed by a click.
/// </summary>
public sealed partial class ToastViewModel : ObservableObject
{
    private readonly ToastManager _owner;
    private readonly TimeSpan _duration;
    private DispatcherTimer? _timer;
    private bool _hovered;

    internal ToastViewModel(ToastManager owner, ToastKind kind, string title, string? detail, IReadOnlyList<ToastAction> actions, TimeSpan duration)
    {
        _owner = owner;
        Kind = kind;
        Title = title;
        Detail = string.IsNullOrWhiteSpace(detail) ? null : detail;
        Actions = actions;
        _duration = duration;
    }

    public ToastKind Kind { get; }

    public string Title { get; }

    public string? Detail { get; }

    public IReadOnlyList<ToastAction> Actions { get; }

    public IReadOnlyList<ToastActionItem> ActionItems => [.. Actions.Select((a, i) => new ToastActionItem(a, i == 0))];

    public ToastAction? PrimaryAction => Actions.Count > 0 ? Actions[0] : null;

    public bool HasDetail => Detail is not null;

    /// <summary>Warnings and errors with a detail or several actions can show everything.</summary>
    public bool CanExpand => Kind is ToastKind.Warning or ToastKind.Error && (HasDetail || Actions.Count > 1);

    /// <summary>Errors and warnings stay until closed or timed out, so they get a close button.</summary>
    public bool HasCloseButton => Kind is ToastKind.Warning or ToastKind.Error;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsCompactDetail), nameof(ShowsCompactAction))]
    public partial bool IsExpanded { get; set; }

    /// <summary>The one-line detail under the title of the compact toast.</summary>
    public bool ShowsCompactDetail => HasDetail && !IsExpanded;

    /// <summary>The first action, beside the text of the compact toast.</summary>
    public bool ShowsCompactAction => PrimaryAction is not null && !IsExpanded;

    /// <summary>The toast's place in the stack: 0 is the newest, in front.</summary>
    [ObservableProperty]
    public partial int Depth { get; set; }

    /// <summary>A click on the toast itself: expands it when it can, otherwise dismisses it.</summary>
    [RelayCommand]
    private void Activate()
    {
        if (CanExpand && !IsExpanded)
        {
            IsExpanded = true;
        }
        else
        {
            Dismiss();
        }
    }

    [RelayCommand]
    private void Run(ToastAction action)
    {
        Dismiss();
        action.Run();
    }

    [RelayCommand]
    public void Dismiss() => _owner.Remove(this);

    /// <summary>The timer pauses while the pointer is over the toast or it is expanded.</summary>
    public void SetHovered(bool hovered)
    {
        _hovered = hovered;
        UpdateTimer();
    }

    partial void OnIsExpandedChanged(bool value) => UpdateTimer();

    internal void Start() => UpdateTimer();

    internal void Stop()
    {
        _timer?.Stop();
        _timer = null;
    }

    private void UpdateTimer()
    {
        if (_hovered || IsExpanded || _duration <= TimeSpan.Zero)
        {
            _timer?.Stop();
            return;
        }

        if (_timer is null)
        {
            _timer = new DispatcherTimer { Interval = _duration };
            _timer.Tick += (_, _) => Dismiss();
        }

        // Restarting gives the full time again after the pointer leaves.
        _timer.Stop();
        _timer.Start();
    }
}

/// <summary>The toasts on screen, newest last. <see cref="Controls.ToastHost"/> shows them as a stack.</summary>
public sealed class ToastManager
{
    /// <summary>Toasts beyond this many are dismissed, oldest first.</summary>
    public const int MaxToasts = 4;

    public ObservableCollection<ToastViewModel> Toasts { get; } = [];

    /// <summary>Shows a toast; callable from any thread.</summary>
    public void Show(ToastKind kind, string title, string? detail = null, IReadOnlyList<ToastAction>? actions = null, TimeSpan? duration = null)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Show(kind, title, detail, actions, duration));
            return;
        }

        var toast = new ToastViewModel(this, kind, title, detail, actions ?? [], duration ?? TimeSpan.FromSeconds(5));
        Toasts.Add(toast);
        while (Toasts.Count > MaxToasts)
        {
            Remove(Toasts[0]);
        }

        UpdateDepths();
        toast.Start();
    }

    internal void Remove(ToastViewModel toast)
    {
        if (!Toasts.Remove(toast))
        {
            return;
        }

        toast.Stop();
        UpdateDepths();
    }

    private void UpdateDepths()
    {
        for (var i = 0; i < Toasts.Count; i++)
        {
            Toasts[i].Depth = Toasts.Count - 1 - i;
        }
    }
}
