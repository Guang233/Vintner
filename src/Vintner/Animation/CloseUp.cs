using System.Collections;
using System.Collections.Specialized;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;

namespace Vintner.Animation;

/// <summary>
/// When an entry leaves a list, the entries after it glide into their new places
/// (<see cref="Moves.CloseUp"/>) instead of jumping there. For an <see cref="ItemsControl"/> or an
/// <see cref="ItemsRepeater"/> whose source reports single removals
/// (<see cref="ViewModels.ListSync"/>).
/// </summary>
public sealed class CloseUp : AvaloniaObject
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<CloseUp, Control, bool>("IsEnabled");

    private static readonly ConditionalWeakTable<Control, Watcher> Watchers = [];

    static CloseUp()
    {
        IsEnabledProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            if (e.NewValue is true && !Watchers.TryGetValue(control, out _))
            {
                Watchers.Add(control, new Watcher(control));
            }
        });
    }

    public static bool GetIsEnabled(Control control) => control.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(Control control, bool value) => control.SetValue(IsEnabledProperty, value);

    private sealed class Watcher
    {
        private readonly Control _control;
        private IEnumerable? _source;
        private List<Point?>? _before; // where each entry still in the list was, null for one not on screen

        public Watcher(Control control)
        {
            _control = control;
            control.PropertyChanged += (_, e) =>
            {
                if (e.Property == ItemsControl.ItemsSourceProperty || e.Property == ItemsRepeater.ItemsSourceProperty)
                {
                    Follow(e.NewValue as IEnumerable);
                }
            };
            // The view may be taken out and put back; the source must not keep it alive meanwhile.
            control.AttachedToVisualTree += (_, _) => Follow(Source);
            control.DetachedFromVisualTree += (_, _) => Follow(null);
            Follow(Source);
        }

        private IEnumerable? Source => (_control as ItemsControl)?.ItemsSource ?? (_control as ItemsRepeater)?.ItemsSource as IEnumerable;

        private void Follow(IEnumerable? source)
        {
            Forget();
            if (_source is INotifyCollectionChanged old)
            {
                old.CollectionChanged -= OnChanged;
            }

            _source = source;
            if (source is INotifyCollectionChanged now)
            {
                now.CollectionChanged += OnChanged;
            }
        }

        private void OnChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Replace)
            {
                return;
            }

            if (e.Action != NotifyCollectionChangedAction.Remove || !_control.IsEffectivelyVisible || Motion.Reduced || Choreo.IsInstant(_control))
            {
                Forget();
                return;
            }

            if (_before is not null)
            {
                _before.RemoveRange(e.OldStartingIndex, e.OldItems!.Count);
                return;
            }

            // The layout has not run yet, so everything still is where it was.
            var places = new Dictionary<object, Point>(ReferenceEqualityComparer.Instance);
            foreach (var child in Children())
            {
                if (child.DataContext is { } item)
                {
                    places[item] = child.Bounds.Position;
                }
            }

            _before = _source!.Cast<object>().Select(item => places.TryGetValue(item, out var at) ? at : (Point?)null).ToList();
            _control.LayoutUpdated += OnLayoutUpdated;
        }

        private IEnumerable<Control> Children() => _control switch
        {
            ItemsControl items => items.GetRealizedContainers(),
            ItemsRepeater repeater => repeater.Children.Where(c => repeater.GetElementIndex(c) >= 0),
            _ => [],
        };

        private void Forget()
        {
            _before = null;
            _control.LayoutUpdated -= OnLayoutUpdated;
        }

        private void OnLayoutUpdated(object? sender, EventArgs e)
        {
            var before = _before!;
            Forget();
            for (var i = 0; i < before.Count; i++)
            {
                var child = (_control as ItemsControl)?.ContainerFromIndex(i) ?? (_control as ItemsRepeater)?.TryGetElement(i);
                if (child is not null && before[i] is { } from && from != child.Bounds.Position)
                {
                    var way = from - child.Bounds.Position;
                    Choreo.Enter(child, Moves.CloseUp with { X = way.X, Y = way.Y });
                }
            }
        }
    }
}
