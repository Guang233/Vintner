using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Vintner.Core.Tracking;

namespace Vintner.Platform.Windows.Processes;

/// <summary>
/// Starts games inside a named Job Object so every descendant is tracked, including
/// processes started by launchers or Locale Emulator (docs/modules/05-launch-and-tracking.md §4).
/// Games that require elevation are started via the shell and tracked by image path.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class WindowsGameProcessHost(ILogger<WindowsGameProcessHost> logger) : IGameProcessHost
{
    public const string JobMethod = "job";
    public const string ImagePathMethod = "image";

    public const string SessionVariable = "VINTNER_SESSION_ID";
    public const string GameVariable = "VINTNER_GAME_ID";

    private readonly ILogger<WindowsGameProcessHost> _logger = logger;

    public static string JobName(Guid sessionId) => $"Local\\Vintner-{sessionId:N}";

    public Task<IGameProcess> StartAsync(GameProcessStartInfo startInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        var plan = startInfo.Plan;
        if (plan.SteamAppId is { } appId)
        {
            // steam://rungameid is handled by the Steam client through the shell.
            Process.Start(new ProcessStartInfo(plan.Command[^1]) { UseShellExecute = true })?.Dispose();
            var steam = new SteamGameProcess(startInfo.SessionId, appId, plan.InstallDirectory);
            LogStarted(startInfo.SessionId, 0, steam.TrackingMethod);
            return Task.FromResult<IGameProcess>(steam);
        }

        var environment = Environment.GetEnvironmentVariables()
            .Cast<DictionaryEntry>()
            .ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        foreach (var name in plan.EnvironmentRemove)
        {
            environment.Remove(name);
        }

        foreach (var (name, value) in plan.EnvironmentSet)
        {
            environment[name] = value;
        }

        environment[SessionVariable] = startInfo.SessionId.ToString("N");
        environment[GameVariable] = plan.GameId.ToString("N");

        var job = Win32.CreateJobObject(0, JobName(startInfo.SessionId));
        if (job == 0)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "CreateJobObject failed.");
        }

        try
        {
            var root = CreateSuspendedInJob(plan.Command, plan.WorkingDirectory, environment, job, out var processId);
            LogStarted(startInfo.SessionId, processId, JobMethod);
            return Task.FromResult<IGameProcess>(new JobGameProcess(startInfo.SessionId, job, root));
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == Win32.ErrorElevationRequired)
        {
            Win32.CloseHandle(job);
            return Task.FromResult<IGameProcess>(StartElevated(startInfo));
        }
        catch
        {
            Win32.CloseHandle(job);
            throw;
        }
    }

    public Task<IGameProcess?> TryReattachAsync(
        Guid sessionId,
        string? trackingMethod,
        string? installDirectory,
        CancellationToken cancellationToken = default)
    {
        if (SteamGameProcess.ParseMethod(trackingMethod) is { } appId)
        {
            var steam = new SteamGameProcess(sessionId, appId, installDirectory ?? string.Empty);
            return Task.FromResult<IGameProcess?>(steam.IsRunning ? steam : null);
        }

        if (trackingMethod == ImagePathMethod)
        {
            if (string.IsNullOrEmpty(installDirectory))
            {
                return Task.FromResult<IGameProcess?>(null);
            }

            var byPath = new ImagePathGameProcess(sessionId, installDirectory, null);
            return Task.FromResult<IGameProcess?>(byPath.Snapshot().Count > 0 ? byPath : null);
        }

        var job = Win32.OpenJobObject(Win32.JobObjectQuery | Win32.JobObjectTerminate, false, JobName(sessionId));
        if (job == 0)
        {
            return Task.FromResult<IGameProcess?>(null);
        }

        var attached = new JobGameProcess(sessionId, job, 0);
        return Task.FromResult<IGameProcess?>(attached.Snapshot().Count > 0 ? attached : null);
    }

    private static unsafe nint CreateSuspendedInJob(
        IReadOnlyList<string> command,
        string workingDirectory,
        IDictionary<string, string> environment,
        nint job,
        out int processId)
    {
        var commandLine = WindowsCommandLine.Build(command) + '\0';
        var environmentBlock = WindowsCommandLine.EnvironmentBlock(environment);
        var startup = new Win32.StartupInfo { Cb = Marshal.SizeOf<Win32.StartupInfo>() };
        var commandBuffer = commandLine.ToCharArray();

        Win32.ProcessInformation info;
        fixed (char* cmd = commandBuffer)
        fixed (char* env = environmentBlock)
        {
            if (!Win32.CreateProcess(
                    null,
                    cmd,
                    0,
                    0,
                    false,
                    Win32.CreateSuspended | Win32.CreateUnicodeEnvironment | Win32.CreateNewProcessGroup,
                    env,
                    workingDirectory,
                    ref startup,
                    out info))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
        }

        try
        {
            if (!Win32.AssignProcessToJobObject(job, info.Process))
            {
                var error = Marshal.GetLastPInvokeError();
                Win32.TerminateProcess(info.Process, 1);
                Win32.CloseHandle(info.Process);
                throw new Win32Exception(error, "AssignProcessToJobObject failed.");
            }

            Win32.ResumeThread(info.Thread);
        }
        finally
        {
            Win32.CloseHandle(info.Thread);
        }

        processId = info.ProcessId;
        return info.Process;
    }

    private ImagePathGameProcess StartElevated(GameProcessStartInfo startInfo)
    {
        var plan = startInfo.Plan;
        var psi = new ProcessStartInfo(plan.Command[0])
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = plan.WorkingDirectory,
            Arguments = WindowsCommandLine.Build(plan.Command.Skip(1)),
        };

        var process = Process.Start(psi) ?? throw new InvalidOperationException("Process.Start returned null.");
        LogStarted(startInfo.SessionId, process.Id, ImagePathMethod);
        return new ImagePathGameProcess(startInfo.SessionId, plan.InstallDirectory, process);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Started session {SessionId} as pid {Pid} (tracking: {Method})")]
    private partial void LogStarted(Guid sessionId, int pid, string method);
}
