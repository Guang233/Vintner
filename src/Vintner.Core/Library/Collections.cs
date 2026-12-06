using System.Globalization;
using System.Text.Json.Serialization;
using Vintner.Core.Games;
using Vintner.Core.Settings;
using Vintner.Core.Steam;

namespace Vintner.Core.Library;

/// <summary>
/// A named group of games (docs/modules/01-library.md §3, FR-LIB-07): manual (an explicit list)
/// or smart (games matching <see cref="Rule"/>).
/// </summary>
public sealed class GameCollection
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    /// <summary>Position among collections (ascending).</summary>
    public int Order { get; set; }

    /// <summary>Members of a manual collection.</summary>
    public List<Guid> GameIds { get; set; } = [];

    /// <summary>Set for smart collections.</summary>
    public CollectionRule? Rule { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public bool IsSmart => Rule is not null;
}

[JsonConverter(typeof(JsonStringEnumConverter<RuleField>))]
public enum RuleField
{
    Title,
    Kind,
    Status,
    Tag,
    Developer,
    Favorite,
    Installed,
    PlaytimeHours,
    LastPlayedDays,
    AddedDays,
    Rating,
}

[JsonConverter(typeof(JsonStringEnumConverter<RuleOperator>))]
public enum RuleOperator
{
    Is,
    IsNot,
    Contains,
    NotContains,
    AtLeast,
    LessThan,

    /// <summary>Within the last N days.</summary>
    Within,

    /// <summary>Not within the last N days (or never).</summary>
    NotWithin,
}

public sealed record RuleCondition(RuleField Field, RuleOperator Operator, string Value);

public sealed record CollectionRule
{
    /// <summary>All conditions must match (otherwise any).</summary>
    public bool MatchAll { get; init; } = true;

    public List<RuleCondition> Conditions { get; init; } = [];
}

/// <summary>Evaluates smart collection rules.</summary>
public static class CollectionRules
{
    /// <summary>The operators that make sense for a field.</summary>
    public static IReadOnlyList<RuleOperator> OperatorsFor(RuleField field) => field switch
    {
        RuleField.Title or RuleField.Tag or RuleField.Developer => [RuleOperator.Contains, RuleOperator.NotContains],
        RuleField.Kind or RuleField.Status or RuleField.Favorite or RuleField.Installed => [RuleOperator.Is, RuleOperator.IsNot],
        RuleField.PlaytimeHours or RuleField.Rating => [RuleOperator.AtLeast, RuleOperator.LessThan],
        _ => [RuleOperator.Within, RuleOperator.NotWithin],
    };

    public static bool Matches(Game game, CollectionRule rule, DateTimeOffset now, PlaytimeMode steamMode)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.Conditions.Count == 0)
        {
            return true;
        }

        return rule.MatchAll
            ? rule.Conditions.All(c => Matches(game, c, now, steamMode))
            : rule.Conditions.Any(c => Matches(game, c, now, steamMode));
    }

    public static bool Matches(Game game, RuleCondition condition, DateTimeOffset now, PlaytimeMode steamMode)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(condition);
        var value = condition.Value.Trim();
        return condition.Field switch
        {
            RuleField.Title => Text(condition.Operator, value, game.Title, game.OriginalTitle, game.SortTitle),
            RuleField.Tag => Text(condition.Operator, value, [.. game.Tags]),
            RuleField.Developer => Text(condition.Operator, value, [.. game.Developers, .. game.Publishers]),
            RuleField.Kind => Equal(condition.Operator, game.Kind.ToString(), value),
            RuleField.Status => Equal(condition.Operator, game.Status.ToString(), value),
            RuleField.Favorite => Equal(condition.Operator, game.IsFavorite.ToString(), value),
            RuleField.Installed => Equal(condition.Operator, game.IsInstalled.ToString(), value),
            RuleField.PlaytimeHours => Compare(condition.Operator, SteamPlaytimeRules.Summarize(game, steamMode).PrimarySeconds / 3600.0, value),
            RuleField.Rating => game.Rating is { } rating ? Compare(condition.Operator, rating, value) : condition.Operator == RuleOperator.LessThan,
            RuleField.LastPlayedDays => Recent(condition.Operator, game.EffectiveLastPlayedAt, value, now),
            RuleField.AddedDays => Recent(condition.Operator, game.AddedAt, value, now),
            _ => false,
        };
    }

    private static bool Text(RuleOperator op, string value, params string?[] candidates)
    {
        var contains = value.Length == 0 || candidates.Any(c => c is not null && CultureInfo.InvariantCulture.CompareInfo.IndexOf(
            c, value, CompareOptions.IgnoreCase | CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType) >= 0);
        return op == RuleOperator.NotContains ? !contains : contains;
    }

    private static bool Equal(RuleOperator op, string actual, string expected)
    {
        var equal = string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
        return op == RuleOperator.IsNot ? !equal : equal;
    }

    private static bool Compare(RuleOperator op, double actual, string value)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var threshold))
        {
            return false;
        }

        return op == RuleOperator.LessThan ? actual < threshold : actual >= threshold;
    }

    private static bool Recent(RuleOperator op, DateTimeOffset? time, string value, DateTimeOffset now)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days))
        {
            return false;
        }

        var within = time is { } t && t >= now.AddDays(-days);
        return op == RuleOperator.NotWithin ? !within : within;
    }
}

public interface ICollectionRepository
{
    Task<IReadOnlyList<GameCollection>> GetAllAsync(CancellationToken cancellationToken = default);

    Task AddAsync(GameCollection collection, CancellationToken cancellationToken = default);

    Task UpdateAsync(GameCollection collection, CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

/// <summary>Collections and their members; raises <see cref="Changed"/> after every change.</summary>
public sealed class CollectionService
{
    private readonly ICollectionRepository _repository;
    private readonly ISettingsService _settings;
    private readonly TimeProvider _time;

    public CollectionService(ICollectionRepository repository, ISettingsService settings, TimeProvider time, LibraryService library)
    {
        ArgumentNullException.ThrowIfNull(library);
        _repository = repository;
        _settings = settings;
        _time = time;

        // Removed games leave manual collections.
        library.Changed += (_, change) =>
        {
            if (change.Kind == LibraryChangeKind.Removed)
            {
                _ = RemoveGameAsync(change.GameId);
            }
        };
    }

    public event EventHandler? Changed;

    /// <summary>Tells listeners to reload after collections were written in bulk.</summary>
    public void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private async Task RemoveGameAsync(Guid gameId)
    {
        var changed = false;
        foreach (var collection in await _repository.GetAllAsync().ConfigureAwait(false))
        {
            if (collection.GameIds.Remove(gameId))
            {
                await _repository.UpdateAsync(collection).ConfigureAwait(false);
                changed = true;
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task<IReadOnlyList<GameCollection>> GetAllAsync(CancellationToken cancellationToken = default) =>
        (await _repository.GetAllAsync(cancellationToken).ConfigureAwait(false)).OrderBy(c => c.Order).ThenBy(c => c.CreatedAt).ToList();

    public async Task<GameCollection> CreateAsync(string name, CollectionRule? rule, IEnumerable<Guid>? games = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var all = await _repository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var collection = new GameCollection
        {
            Name = name.Trim(),
            Rule = rule,
            GameIds = rule is null ? [.. (games ?? []).Distinct()] : [],
            Order = all.Count == 0 ? 0 : all.Max(c => c.Order) + 1,
            CreatedAt = _time.GetUtcNow(),
        };
        await _repository.AddAsync(collection, cancellationToken).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
        return collection;
    }

    public async Task UpdateAsync(GameCollection collection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(collection);
        await _repository.UpdateAsync(collection, cancellationToken).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await _repository.DeleteAsync(id, cancellationToken).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Adds games to, or removes them from, a manual collection.</summary>
    public async Task SetMembershipAsync(Guid collectionId, IReadOnlyCollection<Guid> games, bool member, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(games);
        var collection = (await _repository.GetAllAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(c => c.Id == collectionId);
        if (collection is null || collection.IsSmart)
        {
            return;
        }

        collection.GameIds = member
            ? [.. collection.GameIds.Union(games)]
            : [.. collection.GameIds.Except(games)];
        await UpdateAsync(collection, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether a game belongs to the collection (manual member or matching the rule).</summary>
    public bool Contains(GameCollection collection, Game game)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(game);
        return collection.Rule is { } rule
            ? CollectionRules.Matches(game, rule, _time.GetUtcNow(), _settings.Current.Steam.PlaytimeMode)
            : collection.GameIds.Contains(game.Id);
    }
}
