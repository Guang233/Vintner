using System.Runtime.Versioning;
using Microsoft.Extensions.Logging.Abstractions;
using Vintner.Core.Launching;
using Vintner.Core.Tracking;
using Vintner.Platform.Linux.Processes;

namespace Vintner.Platform.Tests;

/// <summary>Integration tests with real processes. Linux only.</summary>
[SupportedOSPlatform("linux")]
public sealed class LinuxGameProcessHostTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vintner-host-tests-" + Guid.NewGuid().ToString("N"));

    public LinuxGameProcessHostTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    public static TheoryData<bool> Modes => new() { false, true };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>CI runners often have no systemd user instance; cgroup mode is then skipped.</summary>
    private static readonly Lazy<bool> SystemdAvailable = new(() =>
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("systemd-run", "--user --scope --quiet --collect -- true")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            using var probe = System.Diagnostics.Process.Start(psi)!;
            return probe.WaitForExit(5000) && probe.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    });

    private static void SkipUnsupported(bool disableSystemd)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only.");
        Assert.SkipWhen(!disableSystemd && !SystemdAvailable.Value, "No systemd user instance available.");
    }

    private (GameProcessStartInfo Info, string Log) Start(string script)
    {
        var log = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".log");
        File.WriteAllText(log, string.Empty);
        var plan = new LaunchPlan
        {
            GameId = Guid.NewGuid(),
            ProfileId = Guid.NewGuid(),
            GameTitle = "Test game",
            InstallDirectory = _dir,
            ExecutablePath = "/bin/sh",
            Command = ["/bin/sh", "-c", script],
            WorkingDirectory = _dir,
            EnvironmentSet = new Dictionary<string, string> { ["VINTNER_TEST_VAR"] = "hello from env" },
        };
        return (new GameProcessStartInfo(plan, Guid.NewGuid(), log), log);
    }

    private static LinuxGameProcessHost Host(bool disableSystemd) =>
        new(NullLogger<LinuxGameProcessHost>.Instance) { DisableSystemd = disableSystemd };

    private static async Task<IReadOnlyList<ProcessEntry>> WaitFor(IGameProcess process, Func<IReadOnlyList<ProcessEntry>, bool> condition, int seconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            var snapshot = process.Snapshot();
            if (condition(snapshot))
            {
                return snapshot;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Condition not met. Last snapshot: " + string.Join(", ", snapshot.Select(p => p.Name)));
            }

            await Task.Delay(100, Ct);
        }
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task Tracks_descendants_and_writes_output_to_log(bool disableSystemd)
    {
        SkipUnsupported(disableSystemd);
        using var host = Host(disableSystemd);
        var (info, log) = Start("echo \"$VINTNER_TEST_VAR\"; sleep 1.5 & wait");

        await using var process = await host.StartAsync(info, Ct);

        Assert.Equal(disableSystemd ? LinuxGameProcessHost.EnvironMethod : LinuxGameProcessHost.CgroupMethod, process.TrackingMethod);
        var running = await WaitFor(process, s => s.Any(p => p.Name == "sleep"));
        Assert.Contains(running, p => p.Name == "sleep");
        await WaitFor(process, s => s.Count == 0);
        Assert.Contains("hello from env", await File.ReadAllTextAsync(log, Ct), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task Keeps_tracking_children_after_the_root_process_exits(bool disableSystemd)
    {
        SkipUnsupported(disableSystemd);
        using var host = Host(disableSystemd);

        // The "launcher" starts a detached "game" and exits immediately.
        var (info, _) = Start("setsid sleep 2 >/dev/null 2>&1 < /dev/null & exit 0");

        await using var process = await host.StartAsync(info, Ct);

        await WaitFor(process, s => s.Count > 0 && s.All(p => p.Name == "sleep"));
        Assert.Equal(0, await WaitForExitCode(process));
        await WaitFor(process, s => s.Count == 0);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task Stop_terminates_all_processes(bool disableSystemd)
    {
        SkipUnsupported(disableSystemd);
        using var host = Host(disableSystemd);
        var (info, _) = Start("sleep 30 & sleep 30 & wait");
        await using var process = await host.StartAsync(info, Ct);
        await WaitFor(process, s => s.Count(p => p.Name == "sleep") == 2);

        await process.StopAsync(TimeSpan.FromSeconds(3), Ct);

        await WaitFor(process, s => s.Count == 0, seconds: 5);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task Reattaches_to_running_session(bool disableSystemd)
    {
        SkipUnsupported(disableSystemd);
        using var host = Host(disableSystemd);
        var (info, _) = Start("sleep 3");
        await using var process = await host.StartAsync(info, Ct);
        await WaitFor(process, s => s.Any(p => p.Name == "sleep"));

        using var restartedHost = Host(disableSystemd);
        await using var reattached = await restartedHost.TryReattachAsync(info.SessionId, process.TrackingMethod, _dir, Ct);

        Assert.NotNull(reattached);
        Assert.Contains(reattached.Snapshot(), p => p.Name == "sleep");
        await reattached.StopAsync(TimeSpan.FromSeconds(2), Ct);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task Reattach_returns_null_for_unknown_session(bool disableSystemd)
    {
        SkipUnsupported(disableSystemd);
        using var host = Host(disableSystemd);

        var method = disableSystemd ? LinuxGameProcessHost.EnvironMethod : LinuxGameProcessHost.CgroupMethod;
        var result = await host.TryReattachAsync(Guid.NewGuid(), method, _dir, Ct);

        Assert.Null(result);
    }

    private static async Task<int?> WaitForExitCode(IGameProcess process)
    {
        for (var i = 0; i < 50 && process.ExitCode is null; i++)
        {
            await Task.Delay(100, Ct);
        }

        return process.ExitCode;
    }
}
