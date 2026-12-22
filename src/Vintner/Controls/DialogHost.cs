using System.Collections.Specialized;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Vintner.Animation;
using Vintner.Services.Shell;

namespace Vintner.Controls;

/// <summary>
/// Shows the dialogs of a <see cref="DialogManager"/> (Figma "Dialog"): each one a floating
/// island over a scrim, centred in the window. Dialogs grow in on the smooth spring from 96 %
/// and fade out slightly shrinking; with reduced motion they only fade. Escape presses the
/// dialog's cancel button (Button.IsCancel).
/// </summary>
public sealed class DialogHost : Panel
{
    public static readonly StyledProperty<DialogManager?> ManagerProperty =
        AvaloniaProperty.Register<DialogHost, DialogManager?>(nameof(Manager));

    private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(160);

    /// <summary>How long a closing dialog stays while it fades.</summary>
    private static readonly TimeSpan ExitDuration = TimeSpan.FromMilliseconds(140);

    private readonly Border _scrim = new()
    {
        Opacity = 0,
        IsVisible = false,
        Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = FadeDuration }],
    };

    private readonly Dictionary<DialogEntry, Island> _islands = [];

    public DialogHost()
    {
        _scrim[!Border.BackgroundProperty] = this.GetResourceObservable("VtOverlayScrim").ToBinding();
        Children.Add(_scrim);
    }

    public DialogManager? Manager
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

        if (change.OldValue is DialogManager old)
        {
            old.Open.CollectionChanged -= OnOpenChanged;
        }

        foreach (var island in _islands.Values)
        {
            Children.Remove(island);
        }

        _islands.Clear();
        if (change.NewValue is DialogManager manager)
        {
            manager.Open.CollectionChanged += OnOpenChanged;
            foreach (var entry in manager.Open)
            {
                Add(entry);
            }
        }

        UpdateScrim();
    }

    private void OnOpenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (DialogEntry entry in e.OldItems)
            {
                Remove(entry);
            }
        }

        if (e.NewItems is not null)
        {
            foreach (DialogEntry entry in e.NewItems)
            {
                Add(entry);
            }
        }

        UpdateScrim();
    }

    private void Add(DialogEntry entry)
    {
        var island = new Island
        {
            Classes = { "Dialog" },
            Content = entry.Content,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24),
            Focusable = true,
            Opacity = 0,
            RenderTransformOrigin = RelativePoint.Center,
            RenderTransform = TransformOperations.Parse(Motion.Reduced ? "none" : "scale(0.96)"),
            Transitions = Motion.Reduced
                ? [new DoubleTransition { Property = OpacityProperty, Duration = FadeDuration }]
                :
                [
                    new DoubleTransition { Property = OpacityProperty, Duration = FadeDuration },
                    new TransformOperationsTransition { Property = RenderTransformProperty, Duration = Springs.SmoothDuration, Easing = Springs.Smooth },
                ],
        };
        if (entry.Content is ViewModels.Dialogs.ImageViewerDialogViewModel)
        {
            // A picture takes the whole window and brings its own background.
            island.Classes.Set("Dialog", false);
            island.Classes.Set("Viewer", true);
            island.HorizontalAlignment = HorizontalAlignment.Stretch;
            island.VerticalAlignment = VerticalAlignment.Stretch;
            island.Margin = default;
        }

        _islands[entry] = island;
        Children.Add(island);

        Dispatcher.UIThread.Post(() =>
        {
            island.Opacity = 1;
            island.RenderTransform = TransformOperations.Parse("none");
            if (!island.IsKeyboardFocusWithin)
            {
                island.Focus(NavigationMethod.Unspecified);
            }
        }, DispatcherPriority.Render);
    }

    private void Remove(DialogEntry entry)
    {
        if (!_islands.Remove(entry, out var island))
        {
            return;
        }

        // A quick fade (and a slight shrink) out; the island no longer takes input meanwhile.
        island.IsHitTestVisible = false;
        island.Opacity = 0;
        if (!Motion.Reduced)
        {
            island.RenderTransform = TransformOperations.Parse("scale(0.96)");
        }

        DispatcherTimer.RunOnce(() => Children.Remove(island), ExitDuration);
    }

    private void UpdateScrim()
    {
        // Only the newest dialog is shown: it is the one Escape and Enter act on.
        var top = Manager is { Open.Count: > 0 } manager && _islands.TryGetValue(manager.Open[^1], out var newest) ? newest : null;
        foreach (var island in _islands.Values)
        {
            island.IsVisible = island == top;
        }

        var open = _islands.Count > 0;
        if (open)
        {
            _scrim.IsVisible = true;
            _scrim.Opacity = 1;
        }
        else
        {
            _scrim.Opacity = 0;
            DispatcherTimer.RunOnce(() => _scrim.IsVisible = _islands.Count > 0, FadeDuration);
        }

        IsHitTestVisible = open;
    }
}
