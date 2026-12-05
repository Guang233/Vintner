using Vintner.Core.Games;
using Vintner.Core.Localization;

namespace Vintner.Core.Launching;

/// <summary>
/// Builds a <see cref="LaunchPlan"/> from a game, a profile and the global settings
/// (docs/modules/05-launch-and-tracking.md §2). Pure: no processes are started here.
/// </summary>
public static class LaunchPlanBuilder
{
    public static LaunchPlan Build(
        Game game,
        LaunchProfile profile,
        LaunchSettings? globalSettings,
        bool isWindows,
        Func<string, bool> fileExists,
        Func<string, bool> directoryExists)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(profile);

        switch (game.Kind)
        {
            case GameKind.Translated:
                throw new LaunchException(LaunchError.RunnerRequired, LocalizableText.Of("Launch.Error.RunnerRequired"));
            case GameKind.Steam:
                throw new LaunchException(LaunchError.SteamNotSupportedYet, LocalizableText.Of("Launch.Error.SteamNotSupported"));
        }

        var executable = profile.ResolveExecutablePath(game.InstallDirectory);
        if (!fileExists(executable))
        {
            throw new LaunchException(
                LaunchError.ExecutableNotFound,
                LocalizableText.Of("Launch.Error.ExecutableNotFound", ("path", executable)));
        }

        var effective = LaunchSettingsResolver.Resolve(
        [
            (LaunchLayer.Global, globalSettings),
            (LaunchLayer.Game, game.Settings),
            (LaunchLayer.Profile, profile.Settings),
        ]);

        IReadOnlyList<string> profileArguments;
        CommandTemplate template;
        var extraArguments = new List<string>();
        try
        {
            profileArguments = ShellWords.Split(profile.Arguments);
            foreach (var extra in effective.ExtraArguments)
            {
                extraArguments.AddRange(ShellWords.Split(extra));
            }

            template = string.IsNullOrWhiteSpace(effective.CommandTemplate)
                ? CommandTemplate.Empty
                : CommandTemplate.Parse(effective.CommandTemplate);
        }
        catch (FormatException ex)
        {
            throw new LaunchException(
                LaunchError.InvalidArguments,
                LocalizableText.Of("Launch.Error.InvalidArguments", ("detail", ex.Message)),
                ex.Message,
                ex);
        }

        List<string> command = [.. BaseCommand(executable, isWindows), .. profileArguments, .. extraArguments];
        var fullCommand = template.Apply(command);

        var workingDirectory = ResolveWorkingDirectory(effective.WorkingDirectory, game.InstallDirectory, executable);
        if (!directoryExists(workingDirectory))
        {
            throw new LaunchException(
                LaunchError.WorkingDirectoryNotFound,
                LocalizableText.Of("Launch.Error.WorkingDirectoryNotFound", ("path", workingDirectory)));
        }

        var environment = new Dictionary<string, string>(effective.EnvironmentSet, StringComparer.Ordinal);
        var sources = new Dictionary<string, LaunchLayer>(effective.Sources, StringComparer.Ordinal);
        var remove = new HashSet<string>(effective.EnvironmentRemove, StringComparer.Ordinal);
        foreach (var (name, value) in template.Environment)
        {
            environment[name] = value;
            remove.Remove(name);
            sources[LaunchSettingsResolver.EnvironmentKey(name)] = effective.Sources.GetValueOrDefault(
                LaunchSettingsResolver.CommandTemplateKey, LaunchLayer.Profile);
        }

        return new LaunchPlan
        {
            GameId = game.Id,
            ProfileId = profile.Id,
            GameTitle = game.Title,
            InstallDirectory = game.InstallDirectory,
            ExecutablePath = executable,
            Command = fullCommand,
            WorkingDirectory = workingDirectory,
            EnvironmentSet = environment,
            EnvironmentRemove = remove,
            Sources = sources,
        };
    }

    private static IEnumerable<string> BaseCommand(string executable, bool isWindows)
    {
        var extension = Path.GetExtension(executable);
        if (isWindows && (extension.Equals(".bat", StringComparison.OrdinalIgnoreCase)
                          || extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase)))
        {
            return ["cmd.exe", "/c", executable];
        }

        return [executable];
    }

    private static string ResolveWorkingDirectory(string? configured, string installDirectory, string executable)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetDirectoryName(executable) ?? installDirectory;
        }

        return Path.IsPathRooted(configured) ? configured : Path.GetFullPath(Path.Combine(installDirectory, configured));
    }
}
