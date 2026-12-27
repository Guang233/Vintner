using Vintner.Core.Runners;

namespace Vintner.Core.Launching;

/// <summary>
/// Which launch options a Proton build knows.
/// Builds differ in the variables they read, and silently ignore the others.
/// </summary>
public static class ProtonOptionSupport
{
    /// <summary>The options of the catalog that <paramref name="runner"/> ignores; empty when that cannot be told.</summary>
    public static IReadOnlySet<string> Ignored(Runner? runner)
    {
        if (runner is not { Type: RunnerType.Proton })
        {
            return new HashSet<string>();
        }

        try
        {
            // The script handles most variables; newer Wines read some (PROTON_NO_NTSYNC) in the wineserver.
            var script = File.ReadAllBytes(runner.Executable);
            if (script.Length == 0)
            {
                return new HashSet<string>();
            }

            var binary = File.Exists(runner.WineServer) ? File.ReadAllBytes(runner.WineServer) : [];
            return LaunchOptionCatalog.All
                .Where(o => o is { Scope: LaunchOptionScope.Proton, Variable: { } variable } && !Mentions(script, variable) && !Mentions(binary, variable)
                    && !InLibrary(runner, o, variable))
                .Select(o => o.Id)
                .ToHashSet();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new HashSet<string>();
        }
    }

    /// <summary>Some variables are only read by a library of the build; without the library nothing is claimed.</summary>
    private static bool InLibrary(Runner runner, LaunchOption option, string variable)
    {
        if (option.Library is not { } library)
        {
            return false;
        }

        var file = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(runner.WineServer)) ?? string.Empty, "lib", "wine", library);
        return !File.Exists(file) || Mentions(File.ReadAllBytes(file), variable);
    }

    private static bool Mentions(byte[] content, string variable) => content.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(variable)) >= 0;
}
