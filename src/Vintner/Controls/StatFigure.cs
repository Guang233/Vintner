using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Interactivity;
using Avalonia.Media;
using Vintner.Animation;

namespace Vintner.Controls;

/// <summary>
/// A headline figure (Figma "Stats v2" tiles): the numbers of a formatted value large and bold,
/// the units between them small, on one baseline. "2 小时 53 分钟" reads as 2 and 53 with the
/// units set back, in any language, without the caller splitting the text. When it appears or
/// its value changes, the numbers count up (or down) from where they were, slowing as they
/// arrive, like an odometer.
/// </summary>
public sealed partial class StatFigure : TextBlock
{
    public static readonly StyledProperty<string?> ValueProperty =
        AvaloniaProperty.Register<StatFigure, string?>(nameof(Value));

    public static readonly StyledProperty<double> FigureSizeProperty =
        AvaloniaProperty.Register<StatFigure, double>(nameof(FigureSize), 32);

    public static readonly StyledProperty<IBrush?> UnitForegroundProperty =
        AvaloniaProperty.Register<StatFigure, IBrush?>(nameof(UnitForeground));

    /// <summary>Progress of the count (0 to 1).</summary>
    private static readonly StyledProperty<double> CountProperty =
        AvaloniaProperty.Register<StatFigure, double>("Count", 1);

    private static readonly QuinticEaseOut CountEasing = new();

    /// <summary>The value the numbers count from (null: from zero).</summary>
    private string? _from;

    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>Size of the numbers; units use the control's own font size.</summary>
    public double FigureSize
    {
        get => GetValue(FigureSizeProperty);
        set => SetValue(FigureSizeProperty, value);
    }

    public IBrush? UnitForeground
    {
        get => GetValue(UnitForegroundProperty);
        set => SetValue(UnitForegroundProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty)
        {
            _from = change.OldValue as string;
            Count();
        }
        else if (change.Property == CountProperty || change.Property == FigureSizeProperty || change.Property == UnitForegroundProperty)
        {
            Rebuild();
        }
    }

    private long _loaded;

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        _loaded = Stopwatch.GetTimestamp();
        _from = null;
        Count();
    }

    private void Count()
    {
        Transitions = null;
        if (!IsLoaded || Choreo.IsInstant(this) || Motion.Reduced)
        {
            SetValue(CountProperty, 1.0);
            Rebuild();
            return;
        }

        SetValue(CountProperty, 0.0);
        Transitions = [new DoubleTransition { Property = CountProperty, Duration = Moves.CountDuration, Delay = Moves.FiguresDelay(_loaded), Easing = CountEasing }];
        SetValue(CountProperty, 1.0);
    }

    private void Rebuild()
    {
        var inlines = new InlineCollection();
        var count = GetValue(CountProperty);
        var from = _from is null ? [] : Split(_from).Where(p => p.IsNumber).Select(p => p.Text).ToList();
        var parts = Split(Value ?? string.Empty).ToList();
        var numbers = 0;
        foreach (var (text, isNumber) in parts)
        {
            // Counting from the old value only makes sense when it has as many numbers as the new.
            var shown = isNumber ? Between(from.Count == parts.Count(p => p.IsNumber) ? from[numbers] : null, text, count) : text;
            numbers += isNumber ? 1 : 0;
            var run = new Run(shown);
            if (isNumber)
            {
                run.FontSize = FigureSize;
                run.FontWeight = FontWeight.Bold;
            }
            else
            {
                run.FontWeight = FontWeight.SemiBold;
                if (UnitForeground is { } unit)
                {
                    run.Foreground = unit;
                }
            }

            inlines.Add(run);
        }

        Inlines = inlines;
    }

    /// <summary>
    /// <paramref name="to"/> as it reads <paramref name="progress"/> of the way from
    /// <paramref name="from"/> (or zero), with as many decimals; numbers with other separators
    /// (times, grouped thousands) are shown as they are.
    /// </summary>
    internal static string Between(string? from, string to, double progress)
    {
        if (progress >= 1 || Plain().Match(to) is not { Success: true } target)
        {
            return to;
        }

        var separator = target.Groups[2].Success ? target.Groups[2].Value : ".";
        var decimals = target.Groups[3].Length;
        var start = from is not null && Plain().Match(from) is { Success: true } origin ? Parse(origin) : 0;
        var value = start + ((Parse(target) - start) * Math.Clamp(progress, 0, 1));
        return Math.Round(value, decimals).ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
            .Replace(".", separator, StringComparison.Ordinal);
    }

    private static double Parse(Match number) =>
        double.Parse(number.Groups[1].Value + (number.Groups[3].Success ? "." + number.Groups[3].Value : string.Empty), CultureInfo.InvariantCulture);

    /// <summary>Numbers (with their separators) and the text between them, in order.</summary>
    internal static IEnumerable<(string Text, bool IsNumber)> Split(string value)
    {
        var at = 0;
        foreach (Match match in Number().Matches(value))
        {
            if (match.Index > at)
            {
                yield return (value[at..match.Index], false);
            }

            yield return (match.Value, true);
            at = match.Index + match.Length;
        }

        if (at < value.Length)
        {
            yield return (value[at..], false);
        }
    }

    // A dash stands for "none" and is shown as large as a number.
    [GeneratedRegex(@"^(\d+)(?:([.,])(\d+))?$")]
    private static partial Regex Plain();

    [GeneratedRegex(@"\d+(?:[.,:  ]\d+)*|^—$")]
    private static partial Regex Number();
}
