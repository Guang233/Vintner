namespace Vintner.Core.Runners;

public enum RunnerRefKind
{
    /// <summary>Follow the global default runner.</summary>
    Default,

    /// <summary>A specific runner id.</summary>
    Exact,

    /// <summary>The newest installed runner of a family.</summary>
    Latest,
}

/// <summary>
/// How a prefix refers to its runner (docs/03-data-model.md §2.3): <c>default</c>,
/// <c>exact:&lt;RunnerId&gt;</c> or <c>latest:&lt;Family&gt;</c>.
/// </summary>
public readonly record struct RunnerRef(RunnerRefKind Kind, string Value)
{
    public const string DefaultText = "default";

    public static RunnerRef Default { get; } = new(RunnerRefKind.Default, string.Empty);

    public static RunnerRef Exact(string runnerId) => new(RunnerRefKind.Exact, runnerId);

    public static RunnerRef Latest(string family) => new(RunnerRefKind.Latest, family);

    /// <summary>Parses the stored form. Unknown or empty text means <see cref="Default"/>.</summary>
    public static RunnerRef Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text == DefaultText)
        {
            return Default;
        }

        if (text.StartsWith("exact:", StringComparison.Ordinal))
        {
            return Exact(text["exact:".Length..]);
        }

        return text.StartsWith("latest:", StringComparison.Ordinal) ? Latest(text["latest:".Length..]) : Default;
    }

    public override string ToString() => Kind switch
    {
        RunnerRefKind.Exact => "exact:" + Value,
        RunnerRefKind.Latest => "latest:" + Value,
        _ => DefaultText,
    };
}
