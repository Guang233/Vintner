using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Vintner.Animation;

namespace Vintner.Controls;

/// <summary>
/// The mascot, a title and a description, with optional actions as content, for empty pages.
/// Each time it appears, the mascot pops up first and the text and actions follow, so the eye
/// lands on it, then reads.
/// </summary>
public class EmptyState : ContentControl
{
    private Visual? _mascot;
    private Visual? _text;
    private Visual? _actions;

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<EmptyState, string?>(nameof(Title));

    public static readonly StyledProperty<string?> DescriptionProperty =
        AvaloniaProperty.Register<EmptyState, string?>(nameof(Description));

    /// <summary>What the mascot is doing.</summary>
    public static readonly StyledProperty<MascotMood> MascotProperty =
        AvaloniaProperty.Register<EmptyState, MascotMood>(nameof(Mascot));

    public MascotMood Mascot
    {
        get => GetValue(MascotProperty);
        set => SetValue(MascotProperty, value);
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
        if (e.NameScope.Find<Mascot>("PART_Mascot") is { } mascot)
        {
            mascot.Mood = Mascot;
            _mascot = mascot;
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
        if (_mascot is null || _text is null || _actions is null)
        {
            return;
        }

        Choreo.Enter(_mascot, Moves.EmptyIcon);
        Choreo.Enter(_text, Moves.EmptyText, Moves.EmptyTextDelay);
        Choreo.Enter(_actions, Moves.EmptyText, Moves.EmptyTextDelay * 2);
    }
}
