using System.Diagnostics;
using System.Runtime.Versioning;
using Vintner.Core.Tracking;

namespace Vintner.Platform.Linux.Processes;

/// <summary>Shared stop/exit-code handling for Linux tracking strategies.</summary>
[SupportedOSPlatform("linux")]
internal abstract class LinuxGameProcess(Guid sessionId, Process? root) : IGameProcess
{
    public Guid SessionId { get; } = sessionId;

    public abstract string TrackingMethod { get; }

    public int? ExitCode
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

    public abstract IReadOnlyList<ProcessEntry> Snapshot();

    public async Task StopAsync(TimeSpan gracePeriod, CancellationToken cancellationToken = default)
    {
        foreach (var process in Snapshot())
        {
            ProcFs.Signal(process.Pid, ProcFs.SigTerm);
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

    protected virtual void ForceKill()
    {
        foreach (var process in Snapshot())
        {
            ProcFs.Signal(process.Pid, ProcFs.SigKill);
        }
    }

    public ValueTask DisposeAsync()
    {
        root?.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>Tracks all processes in the launch's systemd scope cgroup.</summary>
[SupportedOSPlatform("linux")]
internal sealed class CgroupGameProcess(Guid sessionId, string cgroup, Process? root) : LinuxGameProcess(sessionId, root)
{
    private readonly string _directory = ToSysfs(cgroup);

    public override string TrackingMethod => LinuxGameProcessHost.CgroupMethod;

    public static string ToSysfs(string cgroup) => "/sys/fs/cgroup" + cgroup;

    public override IReadOnlyList<ProcessEntry> Snapshot()
    {
        if (!Directory.Exists(_directory))
        {
            return [];
        }

        var result = new List<ProcessEntry>();
        try
        {
            // Include nested cgroups, in case something inside created sub-groups.
            var files = Directory.EnumerateFiles(_directory, "cgroup.procs", SearchOption.AllDirectories);
            foreach (var file in files)
            {
                foreach (var line in File.ReadLines(file))
                {
                    if (int.TryParse(line, System.Globalization.CultureInfo.InvariantCulture, out var pid) && ProcFs.Describe(pid) is { } entry)
                    {
                        result.Add(entry);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            // The scope is being torn down.
        }

        return result;
    }

    protected override void ForceKill()
    {
        var killFile = Path.Combine(_directory, "cgroup.kill");
        try
        {
            if (File.Exists(killFile))
            {
                File.WriteAllText(killFile, "1");
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fall back to signalling each process.
        }

        base.ForceKill();
    }
}

/// <summary>Finds the launch's processes by the <c>VINTNER_SESSION_ID</c> environment marker.</summary>
[SupportedOSPlatform("linux")]
internal sealed class EnvironGameProcess(Guid sessionId, Process? root) : LinuxGameProcess(sessionId, root)
{
    private readonly string _marker = $"{LinuxGameProcessHost.SessionVariable}={sessionId:N}";

    public override string TrackingMethod => LinuxGameProcessHost.EnvironMethod;

    public override IReadOnlyList<ProcessEntry> Snapshot()
    {
        var uid = ProcFs.Uid;
        var self = Environment.ProcessId;
        var result = new List<ProcessEntry>();
        foreach (var pid in ProcFs.AllPids())
        {
            if (pid == self || ProcFs.ReadUid(pid) != uid || !ProcFs.EnvironmentContains(pid, _marker))
            {
                continue;
            }

            if (ProcFs.Describe(pid) is { } entry)
            {
                result.Add(entry);
            }
        }

        return result;
    }
}
