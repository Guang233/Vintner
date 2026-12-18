using Vintner.Core.Runners;
using Vintner.Localization;

namespace Vintner.ViewModels.Runtime;

/// <summary>Options for picking a runner reference (default / latest of a family / exact).</summary>
public static class RunnerChoices
{
    /// <param name="defaultKey">Label key for the "default" entry, e.g. "follow global default" or "automatic".</param>
    /// <param name="type">Restrict to a runner type (initialized prefixes cannot switch type).</param>
    public static List<OptionItem> Build(RunnerService runners, string defaultKey, RunnerType? type = null)
    {
        ArgumentNullException.ThrowIfNull(runners);
        var resolved = runners.DefaultRunner(type);
        var list = new List<OptionItem>
        {
            OptionItem.Fixed(
                RunnerRef.DefaultText,
                resolved is null
                    ? Localizer.Instance[defaultKey]
                    : Format.Parenthetical(Localizer.Instance[defaultKey], resolved.DisplayName)),
        };

        foreach (var (familyType, family) in runners.InstalledFamilies())
        {
            if (type is not null && familyType != type)
            {
                continue;
            }

            var latest = runners.Resolve(RunnerRef.Latest(family));
            list.Add(OptionItem.Fixed(
                RunnerRef.Latest(family).ToString(),
                Format.Text("Runner.Choice.Latest", ("family", family), ("name", latest?.DisplayName ?? "?"))));
        }

        foreach (var runner in runners.Runners)
        {
            if (type is not null && runner.Type != type)
            {
                continue;
            }

            list.Add(OptionItem.Fixed(RunnerRef.Exact(runner.Id).ToString(), Format.Parenthetical(runner.DisplayName, OriginText(runner.Origin))));
        }

        return list;
    }

    /// <summary>The option for a stored reference; unknown references get their own entry so nothing is silently changed.</summary>
    public static OptionItem Select(List<OptionItem> options, string? reference)
    {
        ArgumentNullException.ThrowIfNull(options);
        var text = RunnerRef.Parse(reference).ToString();
        var match = options.FirstOrDefault(o => (string)o.Value == text);
        if (match is not null)
        {
            return match;
        }

        var missing = OptionItem.Fixed(text, Format.Text("Runner.Choice.Missing", ("ref", text)));
        options.Add(missing);
        return missing;
    }

    public static string OriginText(RunnerOrigin origin) => Localizer.Instance[$"Runner.Origin.{origin}"];
}
