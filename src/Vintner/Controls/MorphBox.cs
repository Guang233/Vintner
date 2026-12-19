using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Vintner.Animation;

namespace Vintner.Controls;

/// <summary>
/// Takes the size of its content with a spring instead of at once: when the content changes
/// (a bar's text and buttons switch), the surface around it stretches or shrinks to the new
/// size (<see cref="Moves.BarMorph"/>) while the content itself is already in place, clipped
/// to the size shown so far.
/// </summary>
public sealed class MorphBox : Decorator
{
    private Size _shown;
    private Size _from;
    private Size _to;
    private long _started;
    private bool _animating;
    private bool _measured;

    public MorphBox()
    {
        ClipToBounds = true;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var target = base.MeasureOverride(availableSize);
        if (!_measured || !IsLoaded || Choreo.IsInstant(this) || Motion.Reduced)
        {
            _measured = true;
            _shown = _to = target;
            return target;
        }

        if (target != _to)
        {
            _from = _shown;
            _to = target;
            _started = Stopwatch.GetTimestamp();
            if (!_animating)
            {
                _animating = true;
                NextFrame();
            }
        }

        return _shown;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // The content is laid out at its final size from the start; only the box around it moves.
        Child?.Arrange(new Rect(0, 0, Math.Max(finalSize.Width, _to.Width), Math.Max(finalSize.Height, _to.Height)));
        return finalSize;
    }

    private void NextFrame()
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            _animating = false;
            _shown = _to;
            InvalidateMeasure();
            return;
        }

        top.RequestAnimationFrame(_ =>
        {
            var progress = Stopwatch.GetElapsedTime(_started) / Moves.BarMorphDuration;
            var eased = Moves.BarMorph.Ease(Math.Clamp(progress, 0, 1));
            _shown = new Size(
                Math.Max(0, _from.Width + ((_to.Width - _from.Width) * eased)),
                Math.Max(0, _from.Height + ((_to.Height - _from.Height) * eased)));
            InvalidateMeasure();
            if (progress < 1)
            {
                NextFrame();
            }
            else
            {
                _animating = false;
                _shown = _to;
            }
        });
    }
}
