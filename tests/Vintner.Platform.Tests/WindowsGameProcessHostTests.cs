using System.Runtime.Versioning;
using Microsoft.Extensions.Logging.Abstractions;
using Vintner.Core.Launching;
using Vintner.Core.Tracking;
using Vintner.Platform.Windows.Processes;

namespace Vintner.Platform.Tests;

public class WindowsCommandLineTests
{
    [Theory]
    [InlineData(new[] { "C:\\Games\\a.exe" }, "C:\\Games\\a.exe")]
    [InlineData(new[] { "C:\\Program Files\\g.exe", "-x" }, "\"C:\\Program Files\\g.exe\" -x")]
    [InlineData(new[] { "a", "" }, "a \"\"")]
    [InlineData(new[] { "a", "say \"hi\"" }, "a \"say \\\"hi\\\"\"")]
    [InlineData(new[] { "a", "C:\\dir with space\\" }, "a \"C:\\dir with space\\\\\"")]
    [InlineData(new[] { "a", "back\\\\slash" }, "a back\\\\slash")]
    public void Build_quotes_per_msvcrt_rules(string[] args, string expected)
    {
        Assert.Equal(expected, WindowsCommandLine.Build(args));
    }

    [Fact]
    public void Environment_block_is_sorted_and_double_null_terminated()
    {
        var block = WindowsCommandLine.EnvironmentBlock(new Dictionary<string, string> { ["b"] = "2", ["A"] = "1" });

        Assert.Equal("A=1\0b=2\0\0", block);
    }
}

/// <summary>Integration tests with real processes. Windows only (run in CI).</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsGameProcessHostTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GameProcessStartInfo Start(string commandLineForCmd)
    {
        var dir = Path.GetTempPath();
        var plan = new LaunchPlan
        {
            GameId = Guid.NewGuid(),
            ProfileId = Guid.NewGuid(),
            GameTitle = "Test game",
            InstallDirectory = dir,
            ExecutablePath = "cmd.exe",
            Command = ["cmd.exe", "/c", commandLineForCmd],
            WorkingDirectory = dir,
        };
        return new GameProcessStartInfo(plan, Guid.NewGuid(), Path.Combine(dir, Guid.NewGuid().ToString("N") + ".log"));
    }

    private static async Task WaitFor(IGameProcess process, Func<IReadOnlyList<ProcessEntry>, bool> condition, int seconds = 15)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition(process.Snapshot()))
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Last snapshot: " + string.Join(", ", process.Snapshot().Select(p => p.Name)));
            }

            await Task.Delay(100, Ct);
        }
    }

    [Fact]
    public async Task Tracks_job_processes_until_exit()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        var host = new WindowsGameProcessHost(NullLogger<WindowsGameProcessHost>.Instance);

        await using var process = await host.StartAsync(Start("ping -n 3 127.0.0.1 >nul"), Ct);

        Assert.Equal(WindowsGameProcessHost.JobMethod, process.TrackingMethod);
        await WaitFor(process, s => s.Any(p => p.Name.Equals("PING.EXE", StringComparison.OrdinalIgnoreCase)));
        await WaitFor(process, s => s.Count == 0);
        Assert.Equal(0, process.ExitCode);
    }

    [Fact]
    public async Task Stop_terminates_the_job()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        var host = new WindowsGameProcessHost(NullLogger<WindowsGameProcessHost>.Instance);
        await using var process = await host.StartAsync(Start("ping -n 60 127.0.0.1 >nul"), Ct);
        await WaitFor(process, s => s.Count > 0);

        await process.StopAsync(TimeSpan.FromSeconds(1), Ct);

        await WaitFor(process, s => s.Count == 0, seconds: 10);
    }

    [Fact]
    public async Task Reattaches_by_job_name()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        var host = new WindowsGameProcessHost(NullLogger<WindowsGameProcessHost>.Instance);
        var info = Start("ping -n 10 127.0.0.1 >nul");
        await using var process = await host.StartAsync(info, Ct);
        await WaitFor(process, s => s.Count > 0);

        await using var reattached = await host.TryReattachAsync(info.SessionId, WindowsGameProcessHost.JobMethod, null, Ct);

        Assert.NotNull(reattached);
        Assert.NotEmpty(reattached.Snapshot());
        await reattached.StopAsync(TimeSpan.FromSeconds(1), Ct);
    }
}
