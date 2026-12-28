using Vintner.Core.Prefixes;
using Vintner.Core.Runners;

namespace Vintner.Core.Launching;

/// <summary>Everything needed to run a Windows program through a runner in a prefix.</summary>
public sealed record RunnerLaunchContext
{
    public required Runner Runner { get; init; }

    public required Prefix Prefix { get; init; }

    /// <summary><c>umu-run</c>; null runs Proton directly (no Steam Linux Runtime container).</summary>
    public string? UmuPath { get; init; }

    /// <summary>Steam root for <c>STEAM_COMPAT_CLIENT_INSTALL_PATH</c> (direct Proton only).</summary>
    public string? SteamRoot { get; init; }

    /// <summary>umu-database id used to apply protonfixes.</summary>
    public string UmuGameId { get; init; } = "umu-default";

    /// <summary>Runner-level launch settings.</summary>
    public LaunchSettings? RunnerSettings { get; init; }

    /// <summary>Lines for the launch log header (runner, prefix, fallbacks).</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    public bool UsesUmu => Runner.Type == RunnerType.Proton && UmuPath is not null;
}

/// <summary>Builds runner command lines and environments.</summary>
public static class RunnerCommand
{
    /// <summary>Command and environment to run <paramref name="program"/> inside the prefix.</summary>
    public static (List<string> Command, Dictionary<string, string> Environment) Run(
        RunnerLaunchContext context, string program, IEnumerable<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(context);
        var env = BaseEnvironment(context);
        List<string> command = context.Runner.Type switch
        {
            RunnerType.Proton when context.UmuPath is { } umu => [umu, program],
            RunnerType.Proton => [context.Runner.Executable, "waitforexitandrun", program],
            _ => [context.Runner.Executable, program],
        };
        command.AddRange(arguments);
        return (command, env);
    }

    /// <summary>Its shell is not the game (see <see cref="Tracking.ProcessClassifier"/>).</summary>
    internal const string WaitScript = "\"$@\"; code=$?; \"$0\" -w; exit $code";

    /// <summary>
    /// The command, lasting until everything started in the prefix has ended. Proton waits by itself; plain
    /// Wine ends with the program it was given, which may only be a launcher that opens the game, and gamescope
    /// closes its screen, with the game on it, as soon as its command ends.
    /// </summary>
    public static List<string> UntilAllEnded(Runner runner, List<string> command)
    {
        ArgumentNullException.ThrowIfNull(runner);
        return runner.Type == RunnerType.Proton
            ? command
            : ["sh", "-c", WaitScript, runner.WineServer ?? "wineserver", .. command];
    }

    /// <summary>Command and environment to install winetricks verbs.</summary>
    public static (List<string> Command, Dictionary<string, string> Environment) Winetricks(
        RunnerLaunchContext context, string? winetricks, IEnumerable<string> verbs)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.UsesUmu)
        {
            // umu runs the winetricks bundled with protonfixes.
            return ([context.UmuPath!, "winetricks", "-q", .. verbs], BaseEnvironment(context));
        }

        if (winetricks is null)
        {
            throw new InvalidOperationException("winetricks is not available.");
        }

        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["WINEPREFIX"] = RealPrefix(context),
            ["WINEDEBUG"] = "-all",
        };
        if (context.Runner.WineBinary is { } wine)
        {
            env["WINE"] = wine;
        }

        if (context.Runner.WineServer is { } server)
        {
            env["WINESERVER"] = server;
        }

        return ([winetricks, "-q", .. verbs], env);
    }

    /// <summary><c>wineserver -k</c> for the prefix, or null when the wineserver is unknown.</summary>
    public static (List<string> Command, Dictionary<string, string> Environment)? KillAll(RunnerLaunchContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var server = context.Runner.WineServer;
        if (server is null || !File.Exists(server))
        {
            return null;
        }

        return ([server, "-k"], new Dictionary<string, string>(StringComparer.Ordinal) { ["WINEPREFIX"] = RealPrefix(context) });
    }

    /// <summary>The directory that is (or will be) the Wine prefix.</summary>
    public static string RealPrefix(RunnerLaunchContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var path = context.Prefix.Path;
        return PrefixLayout.WinePrefix(path)
               ?? (context.Runner.Type == RunnerType.Proton && !context.UsesUmu ? Path.Combine(path, "pfx") : path);
    }

    private static Dictionary<string, string> BaseEnvironment(RunnerLaunchContext context)
    {
        var prefix = context.Prefix.Path;
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        switch (context.Runner.Type)
        {
            case RunnerType.Proton when context.UmuPath is not null:
                env["WINEPREFIX"] = prefix;
                env["PROTONPATH"] = context.Runner.Path;
                env["GAMEID"] = context.UmuGameId;
                env["PROTON_VERB"] = "waitforexitandrun";
                break;
            case RunnerType.Proton:
                env["STEAM_COMPAT_DATA_PATH"] = prefix;
                env["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = context.SteamRoot ?? prefix;

                // protonfixes (GE-Proton and others) needs a game id; without one it falls back to
                // digits in STEAM_COMPAT_DATA_PATH and crashes. 0 = no game-specific fixes.
                env["SteamAppId"] = "0";
                env["SteamGameId"] = "0";
                break;
            default:
                env["WINEPREFIX"] = prefix;
                env["WINEDEBUG"] = "-all";
                if (context.Runner.WineServer is { } server)
                {
                    env["WINESERVER"] = server;
                }

                // DXVK only loads nvapi64.dll when asked to.
                if (context.Prefix.Components.Any(c => c.Kind == ComponentKind.DxvkNvapi))
                {
                    env["DXVK_ENABLE_NVAPI"] = "1";
                }

                break;
        }

        return env;
    }
}
