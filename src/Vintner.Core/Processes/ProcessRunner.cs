namespace Vintner.Core.Processes;

/// <summary>A helper process to run (tools, winetricks, version probes). Not used for games.</summary>
public sealed record ProcessSpec
{
    /// <summary>Program followed by its arguments.</summary>
    public required IReadOnlyList<string> Command { get; init; }

    public string? WorkingDirectory { get; init; }

    public IReadOnlyDictionary<string, string> EnvironmentSet { get; init; } = new Dictionary<string, string>();

    public IReadOnlyCollection<string> EnvironmentRemove { get; init; } = [];
}

public sealed record ProcessResult(int ExitCode, string Output);

/// <summary>Runs short-lived helper processes and captures their output.</summary>
public interface IProcessRunner
{
    /// <param name="onOutput">Receives stdout and stderr lines as they arrive.</param>
    /// <exception cref="System.ComponentModel.Win32Exception">The program could not be started.</exception>
    Task<ProcessResult> RunAsync(ProcessSpec spec, Action<string>? onOutput = null, CancellationToken cancellationToken = default);
}

/// <summary>PATH lookup.</summary>
public static class ExecutableLocator
{
    public static string? FindInPath(string name, string? path = null)
    {
        path ??= Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
