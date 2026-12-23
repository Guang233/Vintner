using Vintner.Core.Launching;
using Vintner.Core.Runners;

namespace Vintner.Core.Tests.Launching;

public sealed class RunnerHistoryTests
{
    private static RunnerSession? Parse(string runner, string ended, string after = "", string before = "") =>
        RunnerHistory.Parse($"Runner:    {runner}\nPrefix:    /p\n=== Output ===\n", $"{before}=== Ended: {ended} ===\n{after}", DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData("Proton-GE Latest [GE-Proton11-6] (proton:steam:Proton-GE Latest) at /home/u/x", "proton:steam:Proton-GE Latest", "Proton-GE Latest", "GE-Proton11-6")]
    [InlineData("Wine (system) (wine:system) at ", "wine:system", "Wine (system)", "Wine (system)")]
    [InlineData("Proton 9.0 (Beta) (proton:steam:Proton 9.0 (Beta)) at /games (old)/x", "proton:steam:Proton 9.0 (Beta)", "Proton 9.0 (Beta)", "Proton 9.0 (Beta)")]
    [InlineData("GE-Proton10-34 (proton:steam:GE-Proton10-34)", "proton:steam:GE-Proton10-34", "GE-Proton10-34", "GE-Proton10-34")] // older logs
    public void The_header_names_the_runner_and_its_build(string line, string id, string name, string build)
    {
        var session = Parse(line, "reason=Exited, exit code=0, ran for 00:01:00, played=00:00:58")!;

        Assert.Equal((id, name, build), (session.RunnerId, session.RunnerName, session.Build));
    }

    [Theory]
    [InlineData("reason=Exited, exit code=0, ran for 00:01:00, played=00:00:58", "", "", true)]
    [InlineData("reason=Exited, exit code=0, played=00:02:52", "", "", true)] // older logs
    [InlineData("reason=Exited, exit code=0, ran for 00:00:24, played=00:00:22", "", "", false)]
    [InlineData("reason=NeverStarted, exit code=0, ran for 00:02:00, played=00:00:00", "", "", false)]
    [InlineData("reason=Exited, exit code=139 (killed by SIGSEGV, segmentation fault), ran for 00:01:30, played=00:01:28", "", "", false)]
    [InlineData("reason=Exited, exit code=0, ran for 00:01:30, played=00:01:28", "=== Diagnosis ===\n- crash in Wine: page fault\n", "", false)]
    [InlineData("reason=Exited, exit code=0, ran for 01:30:00, played=01:30:00", "=== Diagnosis ===\n- crash in Wine: page fault\n", "", true)]
    [InlineData("reason=Exited, exit code=0, ran for 00:01:30, played=00:01:28", "", LaunchLogAnalyzer.StopRequested + "\n", false)]
    public void A_session_ran_well_when_the_game_got_past_its_start(string ended, string after, string before, bool expected) =>
        Assert.Equal(expected, Parse("GE (proton:steam:GE) at /x", ended, after, before)!.RanWell);

    [Fact]
    public void Only_finished_launches_through_a_runner_count()
    {
        Assert.Null(RunnerHistory.Parse("Runner:    GE (proton:steam:GE) at /x\n=== Output ===\n", "still running", DateTimeOffset.UnixEpoch));
        Assert.Null(RunnerHistory.Parse(
            "=== Output ===\nRunner:    GE (proton:steam:GE) at /x\n", "=== Ended: reason=Exited, exit code=0, played=01:00:00 ===", DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void An_updated_latest_is_another_build_which_may_be_installed_under_its_own_name()
    {
        var session = Parse("Proton-GE Latest [GE-Proton11-6] (proton:steam:Proton-GE Latest) at /x", "reason=Exited, exit code=0, played=01:00:00")!;
        var updated = Runner("proton:steam:Proton-GE Latest", "Proton-GE Latest", "GE-Proton11-7");
        var own = Runner("proton:managed:GE-Proton11-6", "GE-Proton11-6", "GE-Proton11-6");

        Assert.Null(session.FindInstalled([updated]));
        Assert.Same(own, session.FindInstalled([updated, own]));
        var same = updated with { Version = "GE-Proton11-6" };
        Assert.Same(same, session.FindInstalled([own, same]));
    }

    private static Runner Runner(string id, string name, string version) => new()
    {
        Id = id,
        Type = RunnerType.Proton,
        Family = "GE-Proton",
        DisplayName = name,
        Version = version,
        Path = "/x",
        Origin = RunnerOrigin.Steam,
        Executable = "/x/proton",
    };
}
