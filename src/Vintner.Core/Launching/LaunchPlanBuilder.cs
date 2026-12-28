using Vintner.Core.Games;
using Vintner.Core.Localization;

namespace Vintner.Core.Launching;

/// <summary>
/// Builds a <see cref="LaunchPlan"/> from a game, a profile and the global settings.
/// Pure: no processes are started here.
/// </summary>
public static class LaunchPlanBuilder
{
    public static LaunchPlan Build(
        Game game,
        LaunchProfile profile,
        LaunchSettings? globalSettings,
        bool isWindows,
        Func<string, bool> fileExists,
        Func<string, bool> directoryExists,
        RunnerLaunchContext? runner = null,
        Func<string, string?>? findProgram = null,
        IReadOnlyList<string>? steamCommand = null,
        string? localeEmulator = null,
        bool debug = false)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(profile);
        var checkPrograms = findProgram is not null;
        findProgram ??= _ => null;

        switch (game.Kind)
        {
            case GameKind.Translated when runner is null:
                throw new LaunchException(LaunchError.RunnerRequired, LocalizableText.Of("Launch.Error.RunnerRequired"));
            case GameKind.Steam:
                return BuildSteam(game, profile, steamCommand, directoryExists);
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
            (LaunchLayer.Runner, runner?.RunnerSettings),
            (LaunchLayer.Prefix, runner?.Prefix.Settings),
            (LaunchLayer.Game, game.Settings),
            (LaunchLayer.Profile, profile.Settings),
        ]);

        var keepsLocale = effective.Locale == LaunchSettings.NoLocale;
        if (keepsLocale)
        {
            effective = effective with { Locale = null };
        }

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

        List<string> command;
        var notes = new List<string>(runner?.Notes ?? []);
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        var sources = new Dictionary<string, LaunchLayer>(effective.Sources, StringComparer.Ordinal);
        if (game.Kind == GameKind.Translated && runner is not null)
        {
            (command, var runnerEnvironment) = RunnerCommand.Run(runner, executable, [.. profileArguments, .. extraArguments]);
            foreach (var (name, value) in runnerEnvironment.Concat(LaunchDiagnostics.Environment(debug)))
            {
                environment[name] = value;
                sources.TryAdd(LaunchSettingsResolver.EnvironmentKey(name), LaunchLayer.Runner);
            }

            if (debug)
            {
                notes.Add("Debug:     debug launch (Wine exceptions and loaded DLLs, DXVK/VKD3D details); settings of the game still win");
            }
        }
        else
        {
            command = [.. BaseCommand(executable, isWindows), .. profileArguments, .. extraArguments];

            // Windows has no per-process locale: Locale Emulator starts the game with one.
            if (isWindows && effective.Locale is not null)
            {
                if (localeEmulator is not null && fileExists(localeEmulator))
                {
                    command = [localeEmulator, "-run", .. command];
                    notes.Add($"Locale:    Locale Emulator ({localeEmulator}), requested {effective.Locale}");
                }
                else
                {
                    notes.Add($"Locale:    {effective.Locale} requested, but Locale Emulator is not configured");
                }
            }
        }

        if (!isWindows)
        {
            if (game.Kind == GameKind.Translated && runner is not null
                && (effective.Gamescope || template.Prefix.Any(LaunchOptionsLine.IsGamescope)))
            {
                command = RunnerCommand.UntilAllEnded(runner.Runner, command);
            }

            command = ApplyWrappers(command, effective, findProgram);
            var guessed = effective.Locale is null && !keepsLocale && game.Kind == GameKind.Translated ? LocaleGuess.For(game.Title, game.InstallDirectory, executable) : null;
            if (guessed is not null)
            {
                notes.Add($"Locale:    {guessed} guessed from the name of the game, its folder or its program; set a locale in the game's settings to change it");
            }

            if ((effective.Locale ?? guessed) is { } locale)
            {
                var layer = effective.Sources.GetValueOrDefault(LaunchSettingsResolver.LocaleKey, guessed is null ? LaunchLayer.Game : LaunchLayer.Runner);
                // Proton drops LC_ALL (Steam sets it to C) and restores it from HOST_LC_ALL.
                string[] names = runner?.Runner.Type == Runners.RunnerType.Proton && game.Kind == GameKind.Translated
                    ? ["LANG", "LC_ALL", "HOST_LC_ALL"]
                    : ["LANG", "LC_ALL"];
                foreach (var name in names)
                {
                    environment[name] = locale;
                    sources.TryAdd(LaunchSettingsResolver.EnvironmentKey(name), layer);
                }
            }
        }

        if (checkPrograms && !isWindows)
        {
            RequireTemplatePrograms(template, findProgram);
        }

        var fullCommand = template.Apply(command);

        var workingDirectory = ResolveWorkingDirectory(effective.WorkingDirectory, game.InstallDirectory, executable);
        if (!directoryExists(workingDirectory))
        {
            throw new LaunchException(
                LaunchError.WorkingDirectoryNotFound,
                LocalizableText.Of("Launch.Error.WorkingDirectoryNotFound", ("path", workingDirectory)));
        }

        foreach (var (name, value) in effective.EnvironmentSet)
        {
            environment[name] = value;
        }

        var remove = new HashSet<string>(effective.EnvironmentRemove, StringComparer.Ordinal);
        foreach (var name in remove)
        {
            environment.Remove(name);
        }

        foreach (var (name, value) in template.Environment)
        {
            // DLL overrides add up: naming one DLL here does not undo those of the prefix.
            environment[name] = name == GameDlls.Variable ? DllOverrides.Merge(value, environment.GetValueOrDefault(name)) : value;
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
            Notes = notes,
            UsesRunner = runner is not null && game.Kind == GameKind.Translated,
            PrefixId = game.Kind == GameKind.Translated ? runner?.Prefix.Id : null,
            RunnerId = game.Kind == GameKind.Translated ? runner?.Runner.Id : null,
            InstallGameFonts = game.Settings.GameFonts != false,
            AsciiPath = game.Settings.AsciiPath == true && runner is not null && game.Kind == GameKind.Translated,
            Debug = debug && runner is not null && game.Kind == GameKind.Translated,
        };
    }

    /// <summary>
    /// Steam games are started by Steam with its own runner, prefix and launch options; Vintner
    /// only sends the <c>steam://rungameid</c> request.
    /// </summary>
    private static LaunchPlan BuildSteam(Game game, LaunchProfile profile, IReadOnlyList<string>? steamCommand, Func<string, bool> directoryExists)
    {
        if (game.SteamAppId is not { } appId || steamCommand is not { Count: > 0 })
        {
            throw new LaunchException(LaunchError.SteamNotFound, LocalizableText.Of("Launch.Error.SteamNotFound"));
        }

        if (!game.IsInstalled)
        {
            throw new LaunchException(LaunchError.NotInstalled, LocalizableText.Of("Launch.Error.NotInstalled"));
        }

        var workingDirectory = directoryExists(game.InstallDirectory)
            ? game.InstallDirectory
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new LaunchPlan
        {
            GameId = game.Id,
            ProfileId = profile.Id,
            GameTitle = game.Title,
            InstallDirectory = game.InstallDirectory,
            ExecutablePath = steamCommand[^1],
            Command = steamCommand,
            WorkingDirectory = workingDirectory,
            SteamAppId = appId,
        };
    }

    /// <summary>Wraps the command: <c>gamescope [args] -- gamemoderun mangohud &lt;command&gt;</c>.</summary>
    private static List<string> ApplyWrappers(List<string> command, EffectiveLaunchSettings effective, Func<string, string?> findProgram)
    {
        string Require(string program) =>
            findProgram(program) ?? throw new LaunchException(
                LaunchError.WrapperNotFound,
                LocalizableText.Of("Launch.Error.WrapperNotFound", ("program", program)));

        if (effective.MangoHud)
        {
            command = [Require("mangohud"), .. command];
        }

        if (effective.GameMode)
        {
            command = [Require("gamemoderun"), .. command];
        }

        if (effective.Gamescope)
        {
            IReadOnlyList<string> args;
            try
            {
                args = ShellWords.Split(effective.GamescopeArguments);
            }
            catch (FormatException ex)
            {
                throw new LaunchException(
                    LaunchError.InvalidArguments,
                    LocalizableText.Of("Launch.Error.InvalidArguments", ("detail", ex.Message)),
                    ex.Message,
                    ex);
            }

            command = [Require("gamescope"), .. args, "--", .. command];
        }

        return command;
    }

    /// <summary>
    /// Wrappers the launch options editor writes (gamescope, gamemoderun, mangohud) are checked
    /// before the start, so a missing one is reported by name instead of as a failed process start.
    /// </summary>
    private static void RequireTemplatePrograms(CommandTemplate template, Func<string, string?> findProgram)
    {
        var known = LaunchOptionCatalog.All.Select(o => o.Program).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var word in template.Prefix)
        {
            if (known.Contains(word) && findProgram(word) is null)
            {
                throw new LaunchException(
                    LaunchError.WrapperNotFound,
                    LocalizableText.Of("Launch.Error.WrapperNotFound", ("program", word)));
            }
        }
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
