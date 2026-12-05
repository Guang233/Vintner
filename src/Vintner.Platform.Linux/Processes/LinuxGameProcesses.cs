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

    public virtual int? ExitCode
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

    public virtual async Task StopAsync(TimeSpan gracePeriod, CancellationToken cancellationToken = default)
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

/// <summary>
/// Tracks a game started by Steam through Steam's <c>reaper</c> process, which wraps every game
/// it launches: <c>reaper SteamLaunch AppId=&lt;id&gt; -- …</c>
/// (docs/modules/05-launch-and-tracking.md §5.2). Until the reaper appears, a placeholder
/// "steam" entry (infrastructure) keeps the launch waiting.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed class SteamGameProcess(Guid sessionId, int appId, Process? launcher) : LinuxGameProcess(sessionId, launcher)
{
    public const string MethodPrefix = "steam:";

    private readonly string _appIdArgument = "AppId=" + appId.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private volatile bool _seen;
    private volatile bool _cancelled;

    /// <summary>The exit code of the <c>steam</c> command says nothing about the game.</summary>
    public override int? ExitCode => null;

    public override string TrackingMethod => MethodPrefix + appId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static int? ParseMethod(string? method) =>
        method is not null && method.StartsWith(MethodPrefix, StringComparison.Ordinal)
        && int.TryParse(method.AsSpan(MethodPrefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    public override IReadOnlyList<ProcessEntry> Snapshot()
    {
        var reaper = FindReaper();
        if (reaper is not { } pid)
        {
            return _seen || _cancelled ? [] : [new ProcessEntry(0, "steam", "waiting for Steam to start " + _appIdArgument)];
        }

        _seen = true;
        var result = new List<ProcessEntry> { new(pid, "Steam app " + appId.ToString(System.Globalization.CultureInfo.InvariantCulture), _appIdArgument) };
        result.AddRange(Descendants(pid).Select(ProcFs.Describe).OfType<ProcessEntry>());
        return result;
    }

    public override async Task StopAsync(TimeSpan gracePeriod, CancellationToken cancellationToken = default)
    {
        if (FindReaper() is null)
        {
            // Still waiting for Steam: stop waiting.
            _cancelled = true;
            return;
        }

        await base.StopAsync(gracePeriod, cancellationToken).ConfigureAwait(false);
    }

    private int? FindReaper()
    {
        var uid = ProcFs.Uid;
        foreach (var pid in ProcFs.AllPids())
        {
            if (ProcFs.ReadComm(pid) != "reaper" || ProcFs.ReadUid(pid) != uid)
            {
                continue;
            }

            try
            {
                var args = ProcFs.ReadCmdline(pid);
                if (args.Contains("SteamLaunch", StringComparer.Ordinal) && args.Contains(_appIdArgument, StringComparer.Ordinal) && !ProcFs.IsZombie(pid))
                {
                    return pid;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Vanished.
            }
        }

        return null;
    }

    private static List<int> Descendants(int root)
    {
        var children = new Dictionary<int, List<int>>();
        foreach (var pid in ProcFs.AllPids())
        {
            if (ProcFs.ReadParentPid(pid) is { } parent)
            {
                if (!children.TryGetValue(parent, out var list))
                {
                    children[parent] = list = [];
                }

                list.Add(pid);
            }
        }

        var result = new List<int>();
        var queue = new Queue<int>([root]);
        while (queue.Count > 0)
        {
            foreach (var child in children.GetValueOrDefault(queue.Dequeue()) ?? [])
            {
                result.Add(child);
                queue.Enqueue(child);
            }
        }

        return result;
    }
}
