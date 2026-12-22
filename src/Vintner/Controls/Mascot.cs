using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Vintner.Services;

namespace Vintner.Controls;

public enum MascotMood
{
    /// <summary>Looks at the user: greetings.</summary>
    Hello,

    /// <summary>Head tilted: nothing here yet, what shall we add?</summary>
    Curious,

    /// <summary>Looks to the side: searched, found nothing.</summary>
    Searching,

    /// <summary>Eyes closed with joy: done.</summary>
    Happy,
}

/// <summary>
/// The drop of wine from Vintner's icon as a character, with a blush and an expression
/// (docs/06-ui-design.md §2). For friendly moments only; never beside errors or crashes.
/// </summary>
public sealed class Mascot : Control
{
    private static readonly IBrush LightBody = new SolidColorBrush(Color.FromRgb(0x86, 0x29, 0x4F)).ToImmutable();
    private static readonly IBrush DarkBody = new SolidColorBrush(Color.FromRgb(0xB5, 0x47, 0x72)).ToImmutable();
    private static readonly IBrush Eyes = new SolidColorBrush(Color.FromRgb(0xFF, 0xF3, 0xEE)).ToImmutable();
    private static readonly IBrush Blush = new SolidColorBrush(Color.FromRgb(0xF0, 0x8C, 0xA4)).ToImmutable();
    private static readonly IPen Lid = new Pen(Eyes, 12, lineCap: PenLineCap.Round).ToImmutable();
    private static readonly Geometry Body = StreamGeometry.Parse(AppIcon.Body);
    private static readonly Geometry Lids = StreamGeometry.Parse("M80 160Q97 136 114 160M142 160Q159 136 176 160");

    public static readonly StyledProperty<MascotMood> MoodProperty = AvaloniaProperty.Register<Mascot, MascotMood>(nameof(Mood));

    static Mascot() => AffectsRender<Mascot>(MoodProperty);

    public Mascot() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public MascotMood Mood
    {
        get => GetValue(MoodProperty);
        set => SetValue(MoodProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        // The shape is drawn on a 256 px grid with some room around it, enough for the tilt.
        var scale = Math.Min(Bounds.Width, Bounds.Height) / 212;
        var tilt = Mood == MascotMood.Curious ? Matrix.CreateRotation(-12 * Math.PI / 180) : Matrix.Identity;
        using (context.PushTransform(
            Matrix.CreateTranslation(-128, -128) * tilt * Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(Bounds.Width / 2, Bounds.Height / 2)))
        {
            context.DrawGeometry(ActualThemeVariant == ThemeVariant.Dark ? DarkBody : LightBody, null, Body);
            var look = Mood == MascotMood.Searching ? 18 : 0;
            if (Mood == MascotMood.Happy)
            {
                context.DrawGeometry(null, Lid, Lids);
            }
            else
            {
                context.DrawEllipse(Eyes, null, new Point(97 + look, 153), 13, 20.5);
                context.DrawEllipse(Eyes, null, new Point(159 + look, 153), 13, 20.5);
            }

            // The cheeks turn with the face; the far one goes a little around the edge.
            using (context.PushGeometryClip(Body))
            {
                context.DrawEllipse(Blush, null, new Point(72 + look, 182), 13, 8);
                context.DrawEllipse(Blush, null, new Point(184 + look, 182), 13, 8);
            }
        }
    }
}
