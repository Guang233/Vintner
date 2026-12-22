using Vintner.Core.Runners;

namespace Vintner.Core.Launching;

/// <summary>
/// Which launch options a Proton build knows (docs/modules/05-launch-and-tracking.md §2.3.1).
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
                .Where(o => o is { Scope: LaunchOptionScope.Proton, Variable: { } variable } && !Mentions(script, variable) && !Mentions(binary, variable))
                .Select(o => o.Id)
                .ToHashSet();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new HashSet<string>();
        }
    }

    private static bool Mentions(byte[] content, string variable) => content.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(variable)) >= 0;
}
