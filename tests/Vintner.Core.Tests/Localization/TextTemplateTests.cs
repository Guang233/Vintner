using System.Globalization;
using Vintner.Core.Localization;

namespace Vintner.Core.Tests.Localization;

public class TextTemplateTests
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [Fact]
    public void Replaces_named_placeholders()
    {
        var result = TextTemplate.Format(
            "Step {current} of {total}",
            new Dictionary<string, object?> { ["current"] = 3, ["total"] = 10 },
            Invariant);

        Assert.Equal("Step 3 of 10", result);
    }

    [Theory]
    [InlineData(0, "0 games match")]
    [InlineData(1, "1 game matches")]
    [InlineData(2, "2 games match")]
    [InlineData("1", "1 game matches")]
    [InlineData("1,234", "1,234 games match")]
    public void Picks_the_singular_or_plural_form(object count, string expected)
    {
        var result = TextTemplate.Format(
            "{count} {count:game matches|games match}", new Dictionary<string, object?> { ["count"] = count }, Invariant);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void Keeps_unknown_placeholders_and_unbalanced_braces()
    {
        var result = TextTemplate.Format("{a} {missing} {broken", new Dictionary<string, object?> { ["a"] = "x" }, Invariant);

        Assert.Equal("x {missing} {broken", result);
    }

    [Fact]
    public void Formats_values_with_the_given_culture()
    {
        var result = TextTemplate.Format("{n}", new Dictionary<string, object?> { ["n"] = 1.5 }, CultureInfo.GetCultureInfo("de-DE"));

        Assert.Equal("1,5", result);
    }

    [Fact]
    public void Null_value_becomes_empty()
    {
        Assert.Equal("[]", TextTemplate.Format("[{v}]", new Dictionary<string, object?> { ["v"] = null }, Invariant));
    }
}
