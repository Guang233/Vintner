using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Material.Icons;
using Vintner.Animation;

namespace Vintner.Controls;

/// <summary>
/// Centered icon + title + description, with optional actions as content.
/// Used for empty pages and "coming soon" placeholders. Each time it appears, the badge pops
/// up first and the text and actions follow, so the eye lands on the icon, then reads.
/// </summary>
public class EmptyState : ContentControl
{
    private Visual? _badge;
    private Visual? _text;
    private Visual? _actions;

    public static readonly StyledProperty<MaterialIconKind> IconProperty =
        AvaloniaProperty.Register<EmptyState, MaterialIconKind>(nameof(Icon), MaterialIconKind.InformationOutline);

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<EmptyState, string?>(nameof(Title));

    public static readonly StyledProperty<string?> DescriptionProperty =
        AvaloniaProperty.Register<EmptyState, string?>(nameof(Description));

    /// <summary>Shows the mascot instead of the icon.</summary>
    public static readonly StyledProperty<MascotMood?> MascotProperty =
        AvaloniaProperty.Register<EmptyState, MascotMood?>(nameof(Mascot));

    public MascotMood? Mascot
    {
        get => GetValue(MascotProperty);
        set => SetValue(MascotProperty, value);
    }

    public MaterialIconKind Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Description
    {
        get => GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _badge = e.NameScope.Find<Visual>("PART_Badge");
        if (Mascot is { } mood && e.NameScope.Find<Mascot>("PART_Mascot") is { } mascot)
        {
            mascot.Mood = mood;
        }

        _text = e.NameScope.Find<Visual>("PART_Text");
        _actions = e.NameScope.Find<Visual>("PART_Actions");
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Play();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && change.NewValue is true && IsLoaded)
        {
            Play();
        }
    }

    private void Play()
    {
        if (_badge is null || _text is null || _actions is null)
        {
            return;
        }

        Choreo.Enter(_badge, Moves.EmptyIcon);
        Choreo.Enter(_text, Moves.EmptyText, Moves.EmptyTextDelay);
        Choreo.Enter(_actions, Moves.EmptyText, Moves.EmptyTextDelay * 2);
    }
}
