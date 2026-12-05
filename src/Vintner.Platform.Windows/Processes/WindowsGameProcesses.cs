using System.Diagnostics;
using System.Runtime.Versioning;
using Vintner.Core.Tracking;

namespace Vintner.Platform.Windows.Processes;

[SupportedOSPlatform("windows")]
internal abstract class WindowsGameProcess(Guid sessionId) : IGameProcess
{
    public Guid SessionId { get; } = sessionId;

    public abstract string TrackingMethod { get; }

    public abstract int? ExitCode { get; }

    public abstract IReadOnlyList<ProcessEntry> Snapshot();

    public async Task StopAsync(TimeSpan gracePeriod, CancellationToken cancellationToken = default)
    {
        // Ask politely first: close main windows.
        foreach (var entry in Snapshot())
        {
            try
            {
                using var process = Process.GetProcessById(entry.Pid);
                process.CloseMainWindow();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Already gone or not accessible.
            }
        }

        var deadline = DateTime.UtcNow + gracePeriod;
        while (DateTime.UtcNow < deadline)
        {
            if (Snapshot().Count == 0)
            {
                return;
            }

            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        }

        ForceKill();
    }

    protected abstract void ForceKill();

    public abstract ValueTask DisposeAsync();

    protected static ProcessEntry Describe(int pid)
    {
        var path = Win32.GetImagePath(pid);
        return new ProcessEntry(pid, path is null ? $"pid-{pid}" : Path.GetFileName(path), path);
    }
}

/// <summary>Tracks every process assigned to the launch's job object.</summary>
[SupportedOSPlatform("windows")]
internal sealed class JobGameProcess(Guid sessionId, nint job, nint rootProcess) : WindowsGameProcess(sessionId)
{
    private nint _job = job;
    private nint _root = rootProcess;

    public override string TrackingMethod => WindowsGameProcessHost.JobMethod;

    public override int? ExitCode =>
        _root != 0 && Win32.GetExitCodeProcess(_root, out var code) && code != Win32.StillActive ? unchecked((int)code) : null;

    public override IReadOnlyList<ProcessEntry> Snapshot() =>
        _job == 0 ? [] : Win32.GetJobProcessIds(_job).Select(Describe).ToList();

    protected override void ForceKill()
    {
        if (_job != 0)
        {
            Win32.TerminateJobObject(_job, 1);
        }
    }

    public override ValueTask DisposeAsync()
    {
        // Closing the handle does not kill the game (no KILL_ON_JOB_CLOSE).
        if (_job != 0)
        {
            Win32.CloseHandle(_job);
            _job = 0;
        }

        if (_root != 0)
        {
            Win32.CloseHandle(_root);
            _root = 0;
        }

        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Fallback for elevated games, which cannot be placed in our job: every process whose
/// image lives under the install directory belongs to the game.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class ImagePathGameProcess(Guid sessionId, string installDirectory, Process? root) : WindowsGameProcess(sessionId)
{
    private readonly string _prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDirectory)) + Path.DirectorySeparatorChar;

    public override string TrackingMethod => WindowsGameProcessHost.ImagePathMethod;

    public override int? ExitCode
    {
        get
        {
            try
            {
                return root is { HasExited: true } ? root.ExitCode : null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }
    }

    public override IReadOnlyList<ProcessEntry> Snapshot()
    {
        var result = new List<ProcessEntry>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                var path = Win32.GetImagePath(process.Id);
                if (path is not null && path.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(new ProcessEntry(process.Id, Path.GetFileName(path), path));
                }
            }
        }

        return result;
    }

    protected override void ForceKill()
    {
        foreach (var entry in Snapshot())
        {
            try
            {
                using var process = Process.GetProcessById(entry.Pid);
                process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Elevated processes cannot be killed without elevation.
            }
        }
    }

    public override ValueTask DisposeAsync()
    {
        root?.Dispose();
        return ValueTask.CompletedTask;
    }
}
