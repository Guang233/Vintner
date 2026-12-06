using Vintner.Core.Games;
using Vintner.Core.Library;

namespace Vintner.Core.Tests.Library;

public class CollectionRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    private static Game VisualNovel() => new()
    {
        Title = "サクラノ詩",
        OriginalTitle = "Sakura no Uta",
        Kind = GameKind.Translated,
        Status = PlayStatus.Playing,
        Tags = ["ADV", "Visual Novel"],
        Developers = ["枕"],
        IsFavorite = true,
        PlaytimeSeconds = 40 * 3600,
        LastPlayedAt = Now.AddDays(-2),
        AddedAt = Now.AddDays(-60),
        Rating = 9,
    };

    private static bool Match(Game game, RuleField field, RuleOperator op, string value) =>
        CollectionRules.Matches(game, new RuleCondition(field, op, value), Now, PlaytimeMode.Both);

    [Theory]
    [InlineData(RuleField.Title, RuleOperator.Contains, "sakura", true)]
    [InlineData(RuleField.Title, RuleOperator.Contains, "サクラ", true)]
    [InlineData(RuleField.Title, RuleOperator.NotContains, "sakura", false)]
    [InlineData(RuleField.Tag, RuleOperator.Contains, "visual novel", true)]
    [InlineData(RuleField.Tag, RuleOperator.Contains, "RPG", false)]
    [InlineData(RuleField.Developer, RuleOperator.Contains, "枕", true)]
    [InlineData(RuleField.Kind, RuleOperator.Is, "Translated", true)]
    [InlineData(RuleField.Kind, RuleOperator.IsNot, "Translated", false)]
    [InlineData(RuleField.Status, RuleOperator.Is, "Completed", false)]
    [InlineData(RuleField.Favorite, RuleOperator.Is, "True", true)]
    [InlineData(RuleField.Installed, RuleOperator.Is, "False", false)]
    [InlineData(RuleField.PlaytimeHours, RuleOperator.AtLeast, "40", true)]
    [InlineData(RuleField.PlaytimeHours, RuleOperator.LessThan, "10", false)]
    [InlineData(RuleField.Rating, RuleOperator.AtLeast, "8", true)]
    [InlineData(RuleField.LastPlayedDays, RuleOperator.Within, "7", true)]
    [InlineData(RuleField.LastPlayedDays, RuleOperator.NotWithin, "1", true)]
    [InlineData(RuleField.AddedDays, RuleOperator.Within, "30", false)]
    [InlineData(RuleField.PlaytimeHours, RuleOperator.AtLeast, "not a number", false)]
    public void Conditions(RuleField field, RuleOperator op, string value, bool expected) =>
        Assert.Equal(expected, Match(VisualNovel(), field, op, value));

    [Fact]
    public void Never_played_games_are_not_recent_and_unrated_games_are_below_any_rating()
    {
        var game = new Game { Title = "New", AddedAt = Now };
        Assert.False(Match(game, RuleField.LastPlayedDays, RuleOperator.Within, "30"));
        Assert.True(Match(game, RuleField.LastPlayedDays, RuleOperator.NotWithin, "30"));
        Assert.False(Match(game, RuleField.Rating, RuleOperator.AtLeast, "1"));
        Assert.True(Match(game, RuleField.Rating, RuleOperator.LessThan, "5"));
    }

    [Fact]
    public void Match_all_or_any()
    {
        var rule = new CollectionRule
        {
            Conditions = [new(RuleField.Tag, RuleOperator.Contains, "ADV"), new(RuleField.Status, RuleOperator.Is, "Completed")],
        };
        Assert.False(CollectionRules.Matches(VisualNovel(), rule, Now, PlaytimeMode.Both));
        Assert.True(CollectionRules.Matches(VisualNovel(), rule with { MatchAll = false }, Now, PlaytimeMode.Both));
        Assert.True(CollectionRules.Matches(VisualNovel(), new CollectionRule(), Now, PlaytimeMode.Both));
    }

    [Fact]
    public void Steam_games_use_the_primary_play_time()
    {
        var game = new Game { Title = "Celeste", Kind = GameKind.Steam, SteamPlaytimeMinutes = 600, PlaytimeSeconds = 3600 };
        Assert.True(CollectionRules.Matches(game, new RuleCondition(RuleField.PlaytimeHours, RuleOperator.AtLeast, "10"), Now, PlaytimeMode.Steam));
        Assert.False(CollectionRules.Matches(game, new RuleCondition(RuleField.PlaytimeHours, RuleOperator.AtLeast, "10"), Now, PlaytimeMode.Vintner));
    }

    [Fact]
    public void Every_field_has_operators() =>
        Assert.All(Enum.GetValues<RuleField>(), f => Assert.NotEmpty(CollectionRules.OperatorsFor(f)));
}
