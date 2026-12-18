using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Vintner.Controls;

/// <summary>
/// A headline figure (Figma "Stats v2" tiles): the numbers of a formatted value large and bold,
/// the units between them small, on one baseline. "2 小时 53 分钟" reads as 2 and 53 with the
/// units set back, in any language, without the caller splitting the text.
/// </summary>
public sealed partial class StatFigure : TextBlock
{
    public static readonly StyledProperty<string?> ValueProperty =
        AvaloniaProperty.Register<StatFigure, string?>(nameof(Value));

    public static readonly StyledProperty<double> FigureSizeProperty =
        AvaloniaProperty.Register<StatFigure, double>(nameof(FigureSize), 32);

    public static readonly StyledProperty<IBrush?> UnitForegroundProperty =
        AvaloniaProperty.Register<StatFigure, IBrush?>(nameof(UnitForeground));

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
        if (change.Property == ValueProperty || change.Property == FigureSizeProperty || change.Property == UnitForegroundProperty)
        {
            Rebuild();
        }
    }

    private void Rebuild()
    {
        var inlines = new InlineCollection();
        foreach (var (text, isNumber) in Split(Value ?? string.Empty))
        {
            var run = new Run(text);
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
    [GeneratedRegex(@"\d+(?:[.,:  ]\d+)*|^—$")]
    private static partial Regex Number();
}
