using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Vintner.Animation;

namespace Vintner.Controls.Charts;

/// <summary>
/// Chart colors: the validated categorical and sequential palettes (light and dark steps),
/// checked against Vintner's card surfaces for colour-vision deficiency and contrast.
/// </summary>
public static class ChartPalette
{
    private static readonly Color[] CategoricalLight = [Hex("#2a78d6"), Hex("#eb6834"), Hex("#1baf7a"), Hex("#eda100"), Hex("#e87ba4")];
    private static readonly Color[] CategoricalDark = [Hex("#3987e5"), Hex("#d95926"), Hex("#199e70"), Hex("#c98500"), Hex("#d55181")];

    /// <summary>
    /// Four steps of the accent hue (wine), low to high magnitude: light to dark on the light
    /// surface, dark to light on the dark one.
    /// </summary>
    private static readonly Color[] SequentialLight = [Hex("#f2c9d6"), Hex("#de8aa5"), Hex("#b5476b"), Hex("#7a1f3d")];
    private static readonly Color[] SequentialDark = [Hex("#5a1e33"), Hex("#8f3456"), Hex("#c75d82"), Hex("#efa3bc")];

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

    /// <summary>How far the chart has grown in (0 to 1), replayed when it loads and when its data changes.</summary>
    public static readonly StyledProperty<double> GrowthProperty =
        AvaloniaProperty.Register<ChartControl, double>(nameof(Growth), 1);

    static ChartControl() => AffectsRender<ChartControl>(GrowthProperty);

    protected ChartControl()
    {
        ClipToBounds = false;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>Linear time of the entrance; each chart eases its own marks (see <see cref="Phase"/>).</summary>
    public double Growth
    {
        get => GetValue(GrowthProperty);
        set => SetValue(GrowthProperty, value);
    }

    /// <summary>How long this chart's entrance runs.</summary>
    protected virtual TimeSpan GrowthDuration => TimeSpan.FromMilliseconds(600);

    private long _loaded;

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        _loaded = Stopwatch.GetTimestamp();
        Replay();
    }

    /// <summary>Grows the chart in again (a subclass calls this when its data changes).</summary>
    protected void Replay()
    {
        if (!IsLoaded || Choreo.IsInstant(this) || Motion.Reduced)
        {
            return;
        }

        Transitions = null;
        Growth = 0;
        Transitions = [new DoubleTransition { Property = GrowthProperty, Duration = GrowthDuration, Delay = Moves.FiguresDelay(_loaded) }];
        Growth = 1;
    }

    /// <summary>
    /// The local time (0 to 1) of mark <paramref name="index"/> of <paramref name="count"/> in a
    /// cascade: the marks start one after another across the first <paramref name="spread"/> of the entrance.
    /// </summary>
    protected static double Phase(double growth, int index, int count, double spread)
    {
        if (growth >= 1)
        {
            return 1;
        }

        var start = count <= 1 ? 0 : spread * index / (count - 1);
        return Math.Clamp((growth - start) / (1 - spread), 0, 1);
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

    protected IBrush Ink => ResourceBrush("VtTextPrimary", IsDark ? Color.Parse("#f2f2f4") : Color.Parse("#111113"));

    protected IBrush MutedInk => ResourceBrush("VtTextTertiary", IsDark ? Color.Parse("#8e8e95") : Color.Parse("#6c6c73"));

    protected IBrush Surface => ResourceBrush("VtBgElevated", IsDark ? Color.Parse("#212124") : Colors.White);

    /// <summary>Single-series marks (shares, one line) wear the accent.</summary>
    protected IBrush Accent => new ImmutableSolidColorBrush(AccentColor);

    protected Color AccentColor => (ResourceBrush("VtAccentDefault", IsDark ? Color.Parse("#b83f66") : Color.Parse("#8e2c48")) as ISolidColorBrush)?.Color ?? Color.Parse("#8e2c48");

    /// <summary>Recessive hairline for gridlines.</summary>
    protected IPen GridPen => new Pen(new ImmutableSolidColorBrush(IsDark ? Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1C, 0x00, 0x00, 0x00)), 1);

    protected IPen BaselinePen => new Pen(new ImmutableSolidColorBrush(IsDark ? Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x40, 0x00, 0x00, 0x00)), 1);

    protected IBrush HoverWash => new ImmutableSolidColorBrush(IsDark ? Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x0D, 0x00, 0x00, 0x00));

    /// <summary>Fills the bounds transparently so the whole chart receives pointer events, not only its marks.</summary>
    protected void DrawHitArea(DrawingContext context) => context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));

    /// <summary>A theme resource (a brush or a color), or the fallback.</summary>
    protected IBrush ResourceBrush(string key, Color fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value)
            ? value switch
            {
                IBrush brush => brush,
                Color color => new ImmutableSolidColorBrush(color),
                _ => new ImmutableSolidColorBrush(fallback),
            }
            : new ImmutableSolidColorBrush(fallback);

    protected string FormatValue(double value) => ValueFormatter?.Invoke(value) ?? value.ToString("N0", CultureInfo.CurrentCulture);

    protected string FormatAxis(double value) => AxisFormatter?.Invoke(value) ?? FormatValue(value);

    /// <summary>
    /// Text ready to draw. A growing chart draws the same labels every frame, and laying out text
    /// is most of what that costs, so each is kept.
    /// </summary>
    protected FormattedText Text(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal)
    {
        var key = (text, size, brush, weight, GetValue(TextElement.FontFamilyProperty));
        if (_texts.TryGetValue(key, out var known))
        {
            return known;
        }

        if (_texts.Count >= MostTexts)
        {
            _texts.Clear();
        }

        return _texts[key] = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(key.Item5, FontStyle.Normal, weight), size, brush);
    }

    private const int MostTexts = 200;

    private readonly Dictionary<(string Text, double Size, IBrush Brush, FontWeight Weight, FontFamily Family), FormattedText> _texts = [];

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
        const double pad = 10, keyWidth = 12, lineGap = 4;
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
        // A small island (Figma "Tooltip"): the elevated surface, a hairline and a soft shadow.
        var border = IsDark ? Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x14, 0x00, 0x00, 0x00);
        var shadow = new BoxShadows(new BoxShadow { OffsetY = 4, Blur = 12, Color = Color.FromArgb(0x24, 0x00, 0x00, 0x00) });
        context.DrawRectangle(Surface, new Pen(new ImmutableSolidColorBrush(border), 1), new RoundedRect(box, 10), shadow);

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
                context.DrawLine(new Pen(new ImmutableSolidColorBrush(key), 3, lineCap: PenLineCap.Round), new Point(left + 1, cursor + (lineHeight / 2)), new Point(left + keyWidth - 1, cursor + (lineHeight / 2)));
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
