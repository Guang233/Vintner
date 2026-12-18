using System.Collections.Specialized;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Vintner.Animation;
using Vintner.Services.Shell;
using Vintner.Views.Shell;

namespace Vintner.Controls;

/// <summary>
/// Shows the toasts of a <see cref="ToastManager"/> as a stack at the bottom centre (Figma "Toast
/// stack"): the newest in front, older ones peeking out above it, smaller. Toasts
/// rise in on the bouncy spring and the stack re-forms on the same spring; with reduced motion
/// they only fade.
/// </summary>
public sealed class ToastHost : Panel
{
    public static readonly StyledProperty<ToastManager?> ManagerProperty =
        AvaloniaProperty.Register<ToastHost, ToastManager?>(nameof(Manager));

    /// <summary>Toasts deeper than this are hidden behind the others.</summary>
    private const int VisibleDepth = 3;

    private static readonly TimeSpan ExitDuration = TimeSpan.FromMilliseconds(160);

    private readonly Dictionary<ToastViewModel, ToastView> _views = [];

    public ToastManager? Manager
    {
        get => GetValue(ManagerProperty);
        set => SetValue(ManagerProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ManagerProperty)
        {
            return;
        }

        if (change.OldValue is ToastManager old)
        {
            old.Toasts.CollectionChanged -= OnToastsChanged;
        }

        foreach (var view in _views.Values)
        {
            Children.Remove(view);
        }

        _views.Clear();
        if (change.NewValue is ToastManager manager)
        {
            manager.Toasts.CollectionChanged += OnToastsChanged;
            foreach (var toast in manager.Toasts)
            {
                Add(toast);
            }
        }
    }

    private void OnToastsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (ToastViewModel toast in e.OldItems)
            {
                Remove(toast);
            }
        }

        if (e.NewItems is not null)
        {
            foreach (ToastViewModel toast in e.NewItems)
            {
                Add(toast);
            }
        }

        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var toast in _views.Keys.ToList())
            {
                Remove(toast);
            }
        }
    }

    private void Add(ToastViewModel toast)
    {
        var view = new ToastView
        {
            DataContext = toast,
            Opacity = 0,
            RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative),
            RenderTransform = TransformOperations.Parse(Motion.Reduced ? "none" : "translateY(24px)"),
        };
        view.Transitions = CreateTransitions();
        _views[toast] = view;
        Children.Add(view); // added last, so drawn in front
        toast.PropertyChanged += OnToastPropertyChanged;

        // Set the resting place after the first frame so the transitions run from the start values.
        Dispatcher.UIThread.Post(() => Place(toast, view), DispatcherPriority.Render);
    }

    private void Remove(ToastViewModel toast)
    {
        if (!_views.Remove(toast, out var view))
        {
            return;
        }

        toast.PropertyChanged -= OnToastPropertyChanged;
        view.IsHitTestVisible = false;
        view.Opacity = 0;
        if (!Motion.Reduced)
        {
            view.RenderTransform = TransformOperations.Parse("translateY(12px) scale(0.96)");
        }

        DispatcherTimer.RunOnce(() => Children.Remove(view), ExitDuration);
    }

    private void OnToastPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ToastViewModel.Depth) && sender is ToastViewModel toast && _views.TryGetValue(toast, out var view))
        {
            Place(toast, view);
        }
    }

    private static void Place(ToastViewModel toast, ToastView view)
    {
        var depth = toast.Depth;
        view.IsHitTestVisible = depth == 0;
        // No partial opacity: a translucent layer would clip the toast's shadow to its bounds.
        view.Opacity = depth >= VisibleDepth ? 0 : 1;
        view.RenderTransform = depth == 0
            ? TransformOperations.Parse("none")
            : TransformOperations.Parse(FormattableString.Invariant($"translateY({-12 * depth}px) scale({1 - 0.06 * depth})"));
    }

    private static Transitions CreateTransitions() => Motion.Reduced
        ? [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(160) }]
        :
        [
            new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(160) },
            new TransformOperationsTransition { Property = RenderTransformProperty, Duration = Springs.BouncyDuration, Easing = Springs.Bouncy },
        ];
}
