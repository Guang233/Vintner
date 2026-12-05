using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Vintner.Core.Detection;
using Vintner.Core.Tracking;

namespace Vintner.Platform.Linux.Processes;

/// <summary>
/// Starts games on Linux and tracks every descendant process
/// (docs/modules/05-launch-and-tracking.md §3):
/// <list type="bullet">
/// <item>preferred: a transient systemd user scope (<c>systemd-run --user --scope</c>), so all
/// descendants — including daemonized ones such as wineserver — share one cgroup;</item>
/// <item>fallback: an environment marker (<c>VINTNER_SESSION_ID</c>) inherited by descendants,
/// found by scanning <c>/proc</c>.</item>
/// </list>
/// Output is written straight to the launch log by the child (not through a pipe), so the
/// game is unaffected if Vintner exits.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed partial class LinuxGameProcessHost(ILogger<LinuxGameProcessHost> logger) : IGameProcessHost, IDisposable
{
    public const string CgroupMethod = "cgroup";
    public const string EnvironMethod = "environ";

    public const string SessionVariable = "VINTNER_SESSION_ID";
    public const string GameVariable = "VINTNER_GAME_ID";
    public const string LogVariable = "VINTNER_LOG_FILE";

    /// <summary>Redirects output to the log file and replaces itself with the game.</summary>
    private const string LaunchScript = "exec \"$@\" </dev/null >>\"$VINTNER_LOG_FILE\" 2>&1";

    private readonly ILogger<LinuxGameProcessHost> _logger = logger;
    private readonly SemaphoreSlim _probeLock = new(1, 1);
    private bool? _systemdAvailable;

    /// <summary>Forces the environment-marker fallback (tests, or systems without systemd).</summary>
    public bool DisableSystemd { get; init; }

    public void Dispose() => _probeLock.Dispose();

    public static string UnitName(Guid sessionId) => $"vintner-{sessionId:N}.scope";

    public async Task<IGameProcess> StartAsync(GameProcessStartInfo startInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        var plan = startInfo.Plan;
        if (plan.SteamAppId is { } appId)
        {
            return StartSteam(startInfo, appId);
        }

        EnsureExecutable(plan.Command[0]);

        var useSystemd = !DisableSystemd && await IsSystemdAvailableAsync(cancellationToken).ConfigureAwait(false);
        List<string> argv = ["/bin/sh", "-c", LaunchScript, "vintner-launch", .. plan.Command];
        if (useSystemd)
        {
            argv =
            [
                "systemd-run", "--user", "--scope", "--quiet", "--collect",
                $"--unit={UnitName(startInfo.SessionId)}",
                $"--description=Vintner: {plan.GameTitle}",
                "--", .. argv,
            ];
        }

        var psi = new ProcessStartInfo(argv[0])
        {
            UseShellExecute = false,
            WorkingDirectory = plan.WorkingDirectory,
        };
        foreach (var arg in argv.Skip(1))
        {
            psi.ArgumentList.Add(arg);
        }

        foreach (var name in plan.EnvironmentRemove)
        {
            psi.Environment.Remove(name);
        }

        foreach (var (name, value) in plan.EnvironmentSet)
        {
            psi.Environment[name] = value;
        }

        psi.Environment[SessionVariable] = startInfo.SessionId.ToString("N");
        psi.Environment[GameVariable] = plan.GameId.ToString("N");
        psi.Environment[LogVariable] = startInfo.LogFilePath;

        var process = Process.Start(psi) ?? throw new InvalidOperationException("Process.Start returned null.");
        LogStarted(startInfo.SessionId, process.Id, useSystemd ? CgroupMethod : EnvironMethod);

        if (!useSystemd)
        {
            return new EnvironGameProcess(startInfo.SessionId, process);
        }

        var cgroup = await WaitForScopeAsync(process, startInfo.SessionId, cancellationToken).ConfigureAwait(false);
        return new CgroupGameProcess(startInfo.SessionId, cgroup, process);
    }

    public async Task<IGameProcess?> TryReattachAsync(
        Guid sessionId,
        string? trackingMethod,
        string? installDirectory,
        CancellationToken cancellationToken = default)
    {
        if (SteamGameProcess.ParseMethod(trackingMethod) is { } appId)
        {
            var steam = new SteamGameProcess(sessionId, appId, null);
            return steam.Snapshot().Any(p => p.Pid > 0) ? steam : null;
        }

        if (trackingMethod == CgroupMethod)
        {
            var cgroup = await QueryScopeCgroupAsync(sessionId, cancellationToken).ConfigureAwait(false);
            if (cgroup is not null && Directory.Exists(CgroupGameProcess.ToSysfs(cgroup)))
            {
                var attached = new CgroupGameProcess(sessionId, cgroup, null);
                if (attached.Snapshot().Count > 0)
                {
                    return attached;
                }
            }

            return null;
        }

        var environ = new EnvironGameProcess(sessionId, null);
        return environ.Snapshot().Count > 0 ? environ : null;
    }

    /// <summary>
    /// Hands the <c>steam://rungameid</c> request to Steam. The command may start the Steam
    /// client itself, so it runs outside the game's scope and its output is discarded.
    /// </summary>
    private SteamGameProcess StartSteam(GameProcessStartInfo startInfo, int appId)
    {
        var plan = startInfo.Plan;
        var psi = new ProcessStartInfo("/bin/sh")
        {
            UseShellExecute = false,
            WorkingDirectory = plan.WorkingDirectory,
        };
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("exec \"$@\" </dev/null >/dev/null 2>&1");
        psi.ArgumentList.Add("vintner-steam");
        foreach (var arg in plan.Command)
        {
            psi.ArgumentList.Add(arg);
        }

        var process = Process.Start(psi) ?? throw new InvalidOperationException("Process.Start returned null.");
        var tracked = new SteamGameProcess(startInfo.SessionId, appId, process);
        LogStarted(startInfo.SessionId, process.Id, tracked.TrackingMethod);
        return tracked;
    }

    private static void EnsureExecutable(string program)
    {
        if (!Path.IsPathRooted(program) || !File.Exists(program))
        {
            return;
        }

        var mode = File.GetUnixFileMode(program);
        if ((mode & UnixFileMode.UserExecute) != 0)
        {
            return;
        }

        var info = ExecutableInspector.Inspect(program);
        if (info.IsLinuxNative)
        {
            // The user explicitly chose this file as a game executable (docs/modules/01-library.md §2.2).
            File.SetUnixFileMode(program, mode | UnixFileMode.UserExecute);
        }
    }

    private async Task<bool> IsSystemdAvailableAsync(CancellationToken cancellationToken)
    {
        if (_systemdAvailable is { } cached)
        {
            return cached;
        }

        await _probeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_systemdAvailable is { } again)
            {
                return again;
            }

            var available = false;
            try
            {
                var psi = new ProcessStartInfo("systemd-run")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                foreach (var arg in new[] { "--user", "--scope", "--quiet", "--collect", "--", "true" })
                {
                    psi.ArgumentList.Add(arg);
                }

                using var probe = Process.Start(psi);
                if (probe is not null)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(TimeSpan.FromSeconds(5));
                    await probe.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                    available = probe.ExitCode == 0;
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or OperationCanceledException or InvalidOperationException)
            {
                available = false;
            }

            _systemdAvailable = available;
            LogSystemdProbe(available);
            return available;
        }
        finally
        {
            _probeLock.Release();
        }
    }

    /// <summary>
    /// systemd-run registers the scope and then execs the command in place, so the started
    /// PID ends up in the scope's cgroup shortly after start.
    /// </summary>
    private static async Task<string> WaitForScopeAsync(Process process, Guid sessionId, CancellationToken cancellationToken)
    {
        var unit = UnitName(sessionId);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            var cgroup = ProcFs.ReadCgroup(process.Id);
            if (cgroup is not null && cgroup.EndsWith("/" + unit, StringComparison.Ordinal))
            {
                return cgroup;
            }

            if (process.HasExited)
            {
                break;
            }

            await Task.Delay(20, cancellationToken).ConfigureAwait(false);
        }

        // The process exited very quickly (or the scope lives elsewhere): ask systemd.
        return await QueryScopeCgroupAsync(sessionId, cancellationToken).ConfigureAwait(false)
               ?? $"/vintner-missing/{unit}";
    }

    private static async Task<string?> QueryScopeCgroupAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        try
        {
            var psi = new ProcessStartInfo("systemctl")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var arg in new[] { "--user", "show", "-p", "ControlGroup", "--value", UnitName(sessionId) })
            {
                psi.ArgumentList.Add(arg);
            }

            using var process = Process.Start(psi);
            if (process is null)
            {
                return null;
            }

            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var value = output.Trim();
            return process.ExitCode == 0 && value.Length > 0 ? value : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Started session {SessionId} as pid {Pid} (tracking: {Method})")]
    private partial void LogStarted(Guid sessionId, int pid, string method);

    [LoggerMessage(Level = LogLevel.Information, Message = "systemd user scopes available: {Available}")]
    private partial void LogSystemdProbe(bool available);
}
