using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;

namespace Vintner.Controls.Charts;

/// <summary>
/// Chart colors: the validated categorical and sequential palettes (light and dark steps),
/// checked against Vintner's card surfaces for colour-vision deficiency and contrast.
/// </summary>
public static class ChartPalette
{
    private static readonly Color[] CategoricalLight = [Hex("#2a78d6"), Hex("#eb6834"), Hex("#1baf7a"), Hex("#eda100"), Hex("#e87ba4")];
    private static readonly Color[] CategoricalDark = [Hex("#3987e5"), Hex("#d95926"), Hex("#199e70"), Hex("#c98500"), Hex("#d55181")];

    /// <summary>Four steps of one hue, low to high magnitude.</summary>
    private static readonly Color[] SequentialLight = [Hex("#b7d3f6"), Hex("#6da7ec"), Hex("#2a78d6"), Hex("#184f95")];
    private static readonly Color[] SequentialDark = [Hex("#104281"), Hex("#256abf"), Hex("#5598e7"), Hex("#9ec5f4")];

    public const int SequentialSteps = 4;

    public static int CategoricalCount => CategoricalLight.Length;

    public static Color Categorical(int slot, bool dark) => (dark ? CategoricalDark : CategoricalLight)[slot % CategoricalLight.Length];

    /// <summary>The folded "other" series: a neutral gray, never a generated hue.</summary>
    public static Color Other(bool dark) => dark ? Hex("#7d7c75") : Hex("#b5b4ad");

    /// <param name="step">1 to <see cref="SequentialSteps"/>.</param>
    public static Color Sequential(int step, bool dark) => (dark ? SequentialDark : SequentialLight)[Math.Clamp(step, 1, SequentialSteps) - 1];

    /// <summary>The empty heat cell.</summary>
    public static Color Empty(bool dark) => dark ? Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x14, 0x00, 0x00, 0x00);

    /// <summary>Text on a categorical fill: near-black on the light yellow, white otherwise.</summary>
    public static Color TextOn(int slot, bool dark) => !dark && slot % CategoricalLight.Length == 3 ? Hex("#0b0b0b") : Colors.White;

    private static Color Hex(string hex) => Color.Parse(hex);
}

/// <summary>One line of a chart tooltip: a value with an optional series key.</summary>
public sealed record TooltipRow(string Value, string? Name = null, Color? Key = null);

/// <summary>Shared drawing helpers: theme-aware ink, text, axis ticks and the hover tooltip.</summary>
public abstract class ChartControl : Control
{
    public static readonly StyledProperty<Func<double, string>?> AxisFormatterProperty =
        AvaloniaProperty.Register<ChartControl, Func<double, string>?>(nameof(AxisFormatter));

    public static readonly StyledProperty<Func<double, string>?> ValueFormatterProperty =
        AvaloniaProperty.Register<ChartControl, Func<double, string>?>(nameof(ValueFormatter));

    protected ChartControl()
    {
        ClipToBounds = false;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>Formats a tick value on the value axis (e.g. "2h").</summary>
    public Func<double, string>? AxisFormatter
    {
        get => GetValue(AxisFormatterProperty);
        set => SetValue(AxisFormatterProperty, value);
    }

    /// <summary>Formats a value in tooltips and labels (e.g. "2 h 5 min").</summary>
    public Func<double, string>? ValueFormatter
    {
        get => GetValue(ValueFormatterProperty);
        set => SetValue(ValueFormatterProperty, value);
    }

    protected Point? HoverPoint { get; private set; }

    protected bool IsDark => ActualThemeVariant == ThemeVariant.Dark;

    protected IBrush Ink => ResourceBrush("SukiText", IsDark ? Color.Parse("#f0efec") : Color.Parse("#0b0b0b"));

    protected IBrush MutedInk => ResourceBrush("SukiLowText", Color.Parse("#898781"));

    protected IBrush Surface => ResourceBrush("SukiCardBackground", IsDark ? Color.Parse("#363623") : Color.Parse("#f9f9f9"));

    /// <summary>Recessive hairline for gridlines.</summary>
    protected IPen GridPen => new Pen(new SolidColorBrush(IsDark ? Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1C, 0x00, 0x00, 0x00)), 1);

    protected IPen BaselinePen => new Pen(new SolidColorBrush(IsDark ? Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x40, 0x00, 0x00, 0x00)), 1);

    protected IBrush HoverWash => new SolidColorBrush(IsDark ? Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x0D, 0x00, 0x00, 0x00));

    /// <summary>Fills the bounds transparently so the whole chart receives pointer events, not only its marks.</summary>
    protected void DrawHitArea(DrawingContext context) => context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

    /// <summary>A theme resource (a brush or a color), or the fallback.</summary>
    protected IBrush ResourceBrush(string key, Color fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value)
            ? value switch
            {
                IBrush brush => brush,
                Color color => new SolidColorBrush(color),
                _ => new SolidColorBrush(fallback),
            }
            : new SolidColorBrush(fallback);

    protected string FormatValue(double value) => ValueFormatter?.Invoke(value) ?? value.ToString("N0", CultureInfo.CurrentCulture);

    protected string FormatAxis(double value) => AxisFormatter?.Invoke(value) ?? FormatValue(value);

    protected FormattedText Text(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(GetValue(TextElement.FontFamilyProperty), FontStyle.Normal, weight), size, brush);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        HoverPoint = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        HoverPoint = null;
        InvalidateVisual();
    }

    /// <summary>Clean axis ticks for values up to <paramref name="max"/>, in multiples of <paramref name="unit"/>.</summary>
    protected static (double Step, double Top) NiceScale(double max, double unit, int maxTicks = 4)
    {
        if (max <= 0)
        {
            return (unit, unit);
        }

        double[] multiples = [0.25, 0.5, 1, 2, 2.5, 5];
        var scaled = max / unit;
        for (var magnitude = 1.0; ; magnitude *= 10)
        {
            foreach (var m in multiples)
            {
                var step = m * magnitude;
                if (scaled / step <= maxTicks)
                {
                    return (step * unit, Math.Ceiling(scaled / step) * step * unit);
                }
            }
        }
    }

    /// <summary>A bar with rounded corners at its data end only (4px), square at the baseline.</summary>
    protected static Geometry DataEndBar(Rect rect, bool roundTop, bool roundRight = false, double radius = 4)
    {
        var r = Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2);
        var g = new StreamGeometry();
        using var c = g.Open();
        if (roundTop)
        {
            c.BeginFigure(rect.BottomLeft, true);
            c.LineTo(new Point(rect.Left, rect.Top + r));
            c.ArcTo(new Point(rect.Left + r, rect.Top), new Size(r, r), 0, false, SweepDirection.Clockwise);
            c.LineTo(new Point(rect.Right - r, rect.Top));
            c.ArcTo(new Point(rect.Right, rect.Top + r), new Size(r, r), 0, false, SweepDirection.Clockwise);
            c.LineTo(rect.BottomRight);
        }
        else if (roundRight)
        {
            c.BeginFigure(rect.TopLeft, true);
            c.LineTo(new Point(rect.Right - r, rect.Top));
            c.ArcTo(new Point(rect.Right, rect.Top + r), new Size(r, r), 0, false, SweepDirection.Clockwise);
            c.LineTo(new Point(rect.Right, rect.Bottom - r));
            c.ArcTo(new Point(rect.Right - r, rect.Bottom), new Size(r, r), 0, false, SweepDirection.Clockwise);
            c.LineTo(rect.BottomLeft);
        }
        else
        {
            c.BeginFigure(rect.TopLeft, true);
            c.LineTo(rect.TopRight);
            c.LineTo(rect.BottomRight);
            c.LineTo(rect.BottomLeft);
        }

        c.EndFigure(true);
        return g;
    }

    /// <summary>Draws a tooltip near <paramref name="anchor"/>, kept inside the control: title, then values (strong) with names.</summary>
    protected void DrawTooltip(DrawingContext context, Point anchor, string title, IReadOnlyList<TooltipRow> rows)
    {
        const double pad = 8, keyWidth = 12, lineGap = 4;
        var header = Text(title, 12, MutedInk);
        var lines = rows.Select(r => (Row: r, Value: Text(r.Value, 13, Ink, FontWeight.SemiBold), Name: r.Name is null ? null : Text(r.Name, 12, MutedInk))).ToList();
        var width = Math.Max(header.Width, lines.Select(l => (l.Row.Key is null ? 0 : keyWidth + 6) + l.Value.Width + (l.Name is null ? 0 : 8 + l.Name.Width)).DefaultIfEmpty().Max()) + (2 * pad);
        var height = pad + header.Height + lines.Sum(l => lineGap + Math.Max(l.Value.Height, l.Name?.Height ?? 0)) + pad;

        var x = anchor.X + 12;
        if (x + width > Bounds.Width)
        {
            x = Math.Max(0, anchor.X - 12 - width);
        }

        var y = Math.Clamp(anchor.Y - (height / 2), 0, Math.Max(0, Bounds.Height - height));
        var box = new Rect(x, y, width, height);
        var background = IsDark ? Color.FromArgb(0xF5, 0x1E, 0x1E, 0x16) : Color.FromArgb(0xFA, 0xFF, 0xFF, 0xFF);
        var border = IsDark ? Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1A, 0x0B, 0x0B, 0x0B);
        context.DrawRectangle(new SolidColorBrush(background), new Pen(new SolidColorBrush(border), 1), box, 6, 6);

        var cursor = y + pad;
        context.DrawText(header, new Point(x + pad, cursor));
        cursor += header.Height;
        foreach (var (row, value, name) in lines)
        {
            cursor += lineGap;
            var lineHeight = Math.Max(value.Height, name?.Height ?? 0);
            var left = x + pad;
            if (row.Key is { } key)
            {
                // Line keys, not boxes.
                context.DrawLine(new Pen(new SolidColorBrush(key), 3, lineCap: PenLineCap.Round), new Point(left + 1, cursor + (lineHeight / 2)), new Point(left + keyWidth - 1, cursor + (lineHeight / 2)));
                left += keyWidth + 6;
            }

            context.DrawText(value, new Point(left, cursor + ((lineHeight - value.Height) / 2)));
            if (name is not null)
            {
                context.DrawText(name, new Point(left + value.Width + 8, cursor + ((lineHeight - name.Height) / 2)));
            }

            cursor += lineHeight;
        }
    }
}
