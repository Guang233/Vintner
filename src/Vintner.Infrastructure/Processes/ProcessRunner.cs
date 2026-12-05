using System.Diagnostics;
using System.Text;
using Vintner.Core.Processes;

namespace Vintner.Infrastructure.Processes;

/// <summary>Runs helper processes, streaming their output (docs/modules/03-prefix.md §9).</summary>
internal sealed class ProcessRunner : IProcessRunner
{
    private const int MaxCapturedChars = 256 * 1024;

    public async Task<ProcessResult> RunAsync(ProcessSpec spec, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var start = new ProcessStartInfo(spec.Command[0])
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            WorkingDirectory = spec.WorkingDirectory ?? string.Empty,
        };
        foreach (var arg in spec.Command.Skip(1))
        {
            start.ArgumentList.Add(arg);
        }

        foreach (var name in spec.EnvironmentRemove)
        {
            start.Environment.Remove(name);
        }

        foreach (var (name, value) in spec.EnvironmentSet)
        {
            start.Environment[name] = value;
        }

        var output = new StringBuilder();
        var gate = new Lock();
        void OnLine(string? line)
        {
            if (line is null)
            {
                return;
            }

            lock (gate)
            {
                if (output.Length < MaxCapturedChars)
                {
                    output.AppendLine(line);
                }
            }

            onOutput?.Invoke(line);
        }

        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => OnLine(e.Data);
        process.ErrorDataReceived += (_, e) => OnLine(e.Data);
        process.Start();
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }

            throw;
        }

        lock (gate)
        {
            return new ProcessResult(process.ExitCode, output.ToString());
        }
    }
}
