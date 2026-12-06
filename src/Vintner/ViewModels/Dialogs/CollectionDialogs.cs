using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SukiUI.Dialogs;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Localization;
using Vintner.Services;

namespace Vintner.ViewModels.Dialogs;

/// <summary>A manual collection with a check box for one game.</summary>
public sealed partial class MembershipRow(GameCollection collection, bool isMember, Func<MembershipRow, bool, Task> changed) : ViewModelBase
{
    public GameCollection Collection { get; } = collection;

    public string Name => Collection.Name;

    [ObservableProperty]
    public partial bool IsMember { get; set; } = isMember;

    partial void OnIsMemberChanged(bool value) => _ = changed(this, value);
}

/// <summary>Adds a game to manual collections, or to a new one (FR-LIB-07).</summary>
public sealed partial class CollectionMembershipDialogViewModel : ViewModelBase
{
    private readonly ISukiDialog _dialog;
    private readonly CollectionService _collections;
    private readonly Game _game;

    public CollectionMembershipDialogViewModel(ISukiDialog dialog, CollectionService collections, Game game)
    {
        _dialog = dialog;
        _collections = collections;
        _game = game;
        LoadAsync().Forget();
    }

    public string GameTitle => _game.Title;

    public ObservableCollection<MembershipRow> Rows { get; } = [];

    public bool HasRows => Rows.Count > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string NewName { get; set; } = string.Empty;

    private bool CanCreate() => !string.IsNullOrWhiteSpace(NewName);

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task Create()
    {
        var collection = await _collections.CreateAsync(NewName, null, [_game.Id]);
        NewName = string.Empty;
        Rows.Add(new MembershipRow(collection, true, OnChangedAsync));
        OnPropertyChanged(nameof(HasRows));
    }

    [RelayCommand]
    private void Close() => _dialog.Dismiss();

    private async Task LoadAsync()
    {
        foreach (var collection in (await _collections.GetAllAsync()).Where(c => !c.IsSmart))
        {
            Rows.Add(new MembershipRow(collection, collection.GameIds.Contains(_game.Id), OnChangedAsync));
        }

        OnPropertyChanged(nameof(HasRows));
    }

    private Task OnChangedAsync(MembershipRow row, bool member) =>
        _collections.SetMembershipAsync(row.Collection.Id, [_game.Id], member);
}

/// <summary>One condition of a smart collection.</summary>
public sealed partial class RuleRowViewModel : ViewModelBase
{
    private readonly Action _changed;

    public RuleRowViewModel(RuleCondition? condition, Action changed, Action<RuleRowViewModel> remove)
    {
        _changed = changed;
        RemoveCommand = new RelayCommand(() => remove(this));
        Fields = Enum.GetValues<RuleField>().Select(f => OptionItem.Localized(f, $"Collection.Field.{f}")).ToList();
        SelectedField = Fields.First(f => (RuleField)f.Value == (condition?.Field ?? RuleField.Tag));
        if (condition is not null)
        {
            SelectedOperator = Operators.FirstOrDefault(o => (RuleOperator)o.Value == condition.Operator) ?? Operators[0];
            if (HasChoices)
            {
                SelectedChoice = Choices.FirstOrDefault(c => string.Equals((string)c.Value, condition.Value, StringComparison.OrdinalIgnoreCase)) ?? Choices[0];
            }
            else
            {
                Value = condition.Value;
            }
        }
    }

    public IRelayCommand RemoveCommand { get; }

    public IReadOnlyList<OptionItem> Fields { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChoices), nameof(HasText), nameof(Unit))]
    public partial OptionItem SelectedField { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<OptionItem> Operators { get; set; } = [];

    [ObservableProperty]
    public partial OptionItem? SelectedOperator { get; set; }

    /// <summary>Values to pick from for kind, status and yes/no fields.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<OptionItem> Choices { get; set; } = [];

    [ObservableProperty]
    public partial OptionItem? SelectedChoice { get; set; }

    [ObservableProperty]
    public partial string Value { get; set; } = string.Empty;

    public bool HasChoices => Choices.Count > 0;

    public bool HasText => !HasChoices;

    /// <summary>"hours", "days" or nothing, after the value box.</summary>
    public string Unit => (RuleField)SelectedField.Value switch
    {
        RuleField.PlaytimeHours => Localizer.Instance["Collection.Unit.Hours"],
        RuleField.LastPlayedDays or RuleField.AddedDays => Localizer.Instance["Collection.Unit.Days"],
        _ => string.Empty,
    };

    public RuleCondition? ToCondition()
    {
        if (SelectedOperator is null)
        {
            return null;
        }

        var value = HasChoices ? SelectedChoice?.Value as string : Value.Trim();
        return value is null ? null : new RuleCondition((RuleField)SelectedField.Value, (RuleOperator)SelectedOperator.Value, value);
    }

    partial void OnSelectedFieldChanged(OptionItem value)
    {
        var field = (RuleField)value.Value;
        Operators = CollectionRules.OperatorsFor(field).Select(o => OptionItem.Localized(o, $"Collection.Operator.{o}")).ToList();
        SelectedOperator = Operators[0];
        Choices = field switch
        {
            RuleField.Kind => Enum.GetValues<GameKind>().Select(k => OptionItem.Localized(k.ToString(), $"Game.Kind.{k}")).ToList(),
            RuleField.Status => Enum.GetValues<PlayStatus>().Select(s => OptionItem.Localized(s.ToString(), $"Game.Status.{s}")).ToList(),
            RuleField.Favorite or RuleField.Installed =>
            [
                OptionItem.Localized(bool.TrueString, "Common.Yes"),
                OptionItem.Localized(bool.FalseString, "Common.No"),
            ],
            _ => [],
        };
        SelectedChoice = Choices.Count > 0 ? Choices[0] : null;
        Value = field switch
        {
            RuleField.PlaytimeHours => "10",
            RuleField.LastPlayedDays or RuleField.AddedDays => "30",
            RuleField.Rating => "8",
            _ => string.Empty,
        };
        _changed();
    }

    partial void OnSelectedOperatorChanged(OptionItem? value) => _changed();

    partial void OnSelectedChoiceChanged(OptionItem? value) => _changed();

    partial void OnValueChanged(string value) => _changed();
}

/// <summary>Creates or edits a collection; smart collections get a rule editor with a live count.</summary>
public sealed partial class CollectionEditorDialogViewModel : ViewModelBase
{
    private readonly ISukiDialog _dialog;
    private readonly CollectionService _collections;
    private readonly IReadOnlyList<Game> _games;
    private readonly GameCollection? _existing;

    /// <param name="existing">Null to create a collection.</param>
    public CollectionEditorDialogViewModel(ISukiDialog dialog, CollectionService collections, IReadOnlyList<Game> games, GameCollection? existing, bool smart = false)
    {
        _dialog = dialog;
        _collections = collections;
        _games = games;
        _existing = existing;
        Name = existing?.Name ?? string.Empty;
        IsSmart = existing?.IsSmart ?? smart;
        MatchModes = [OptionItem.Localized(true, "Collection.MatchAll"), OptionItem.Localized(false, "Collection.MatchAny")];
        SelectedMatchMode = MatchModes[existing?.Rule is { MatchAll: false } ? 1 : 0];
        foreach (var condition in existing?.Rule?.Conditions ?? [])
        {
            Rules.Add(new RuleRowViewModel(condition, UpdateCount, Remove));
        }

        if (IsSmart && Rules.Count == 0)
        {
            Rules.Add(new RuleRowViewModel(null, UpdateCount, Remove));
        }

        UpdateCount();
    }

    public bool IsNew => _existing is null;

    public string Heading => Localizer.Instance[IsNew ? "Collection.New" : "Collection.Edit"];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Name { get; set; }

    /// <summary>Only chosen when creating; a collection keeps its type.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsManual))]
    public partial bool IsSmart { get; set; }

    public bool IsManual => !IsSmart;

    public IReadOnlyList<OptionItem> MatchModes { get; }

    [ObservableProperty]
    public partial OptionItem SelectedMatchMode { get; set; }

    public ObservableCollection<RuleRowViewModel> Rules { get; } = [];

    [ObservableProperty]
    public partial string CountText { get; set; } = string.Empty;

    /// <summary>Games matching the current rule.</summary>
    public int MatchCount { get; private set; }

    partial void OnIsSmartChanged(bool value)
    {
        if (value && Rules.Count == 0)
        {
            Rules.Add(new RuleRowViewModel(null, UpdateCount, Remove));
        }

        UpdateCount();
    }

    partial void OnSelectedMatchModeChanged(OptionItem value) => UpdateCount();

    [RelayCommand]
    private void AddRule()
    {
        Rules.Add(new RuleRowViewModel(null, UpdateCount, Remove));
        UpdateCount();
    }

    private bool CanSave() => !string.IsNullOrWhiteSpace(Name);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        var rule = IsSmart ? BuildRule() : null;
        if (_existing is null)
        {
            await _collections.CreateAsync(Name, rule);
        }
        else
        {
            _existing.Name = Name.Trim();
            _existing.Rule = rule;
            await _collections.UpdateAsync(_existing);
        }

        _dialog.Dismiss();
    }

    [RelayCommand]
    private void Cancel() => _dialog.Dismiss();

    private CollectionRule BuildRule() => new()
    {
        MatchAll = SelectedMatchMode.Value is true,
        Conditions = [.. Rules.Select(r => r.ToCondition()).OfType<RuleCondition>()],
    };

    private void Remove(RuleRowViewModel row)
    {
        Rules.Remove(row);
        UpdateCount();
    }

    private void UpdateCount()
    {
        if (!IsSmart || SelectedMatchMode is null)
        {
            CountText = string.Empty;
            return;
        }

        var probe = new GameCollection { Rule = BuildRule() };
        MatchCount = _games.Count(g => !g.IsHidden && _collections.Contains(probe, g));
        CountText = Format.Text("Collection.Matches", ("count", MatchCount.ToString("N0", CultureInfo.CurrentCulture)));
    }
}
