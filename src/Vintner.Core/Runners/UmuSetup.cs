using Microsoft.Extensions.Logging;
using Vintner.Core.Localization;
using Vintner.Core.Processes;
using Vintner.Core.Settings;
using Vintner.Core.Steam;
using Vintner.Core.Tasks;

namespace Vintner.Core.Runners;

/// <summary>
/// Gets umu and its Steam Linux Runtime ready before the first Proton launch
/// (docs/modules/02-runners.md §7.1). Without it Proton runs on the host: no container libraries,
/// and a locale the system has not generated (often <c>ja_JP.UTF-8</c>) makes Japanese text
/// mojibake; inside the runtime pressure-vessel generates it. The runtime is about 800 MB, so
/// it is fetched as a visible background task rather than during the game's start.
/// </summary>
public sealed partial class UmuSetup(
    RunnerService runners,
    RunnerInstaller installer,
    ITaskQueue tasks,
    IProcessRunner processes,
    ISettingsService settings,
    ILogger<UmuSetup> logger)
{
    /// <summary>Default Steam app id of the runtime when a build has no <c>toolmanifest.vdf</c> (Steam Linux Runtime 3, sniper).</summary>
    public const string DefaultRuntime = "1628350";

    /// <summary>Whether launching through <paramref name="runner"/> needs <see cref="Enqueue"/> first.</summary>
    public bool IsNeeded(Runner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        return runner.Type == RunnerType.Proton
               && settings.Current.Runners.UseUmu
               && (runners.Umu().Origin == ToolOrigin.Missing || !File.Exists(MarkerPath(runner)));
    }

    /// <summary>
    /// Installs umu if needed and runs it once so that it downloads (or updates) the runtime.
    /// A preparation already running for the same runtime is returned instead of starting another.
    /// </summary>
    public BackgroundTask Enqueue(Runner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        var runtime = RequiredRuntime(runner.Path);
        lock (_pending)
        {
            if (_pending.TryGetValue(runtime, out var running) && !running.IsFinished)
            {
                return running;
            }

            var task = tasks.Enqueue(new BackgroundTaskRequest
            {
                Title = LocalizableText.Of("Task.PrepareUmu"),
                Locks = ["tool:umu"],
                Work = ctx => PrepareAsync(runner, ctx),
            });
            _pending[runtime] = task;
            return task;
        }
    }

    private readonly Dictionary<string, BackgroundTask> _pending = new(StringComparer.Ordinal);

    /// <summary>The Steam Linux Runtime a Proton build asks for (<c>require_tool_appid</c> in <c>toolmanifest.vdf</c>).</summary>
    public static string RequiredRuntime(string runnerPath)
    {
        var manifest = KeyValues.TryParseFile(Path.Combine(runnerPath, "toolmanifest.vdf"));
        return manifest?["manifest"]?.GetString("require_tool_appid") is { Length: > 0 } id && id.All(char.IsAsciiDigit) ? id : DefaultRuntime;
    }

    private string MarkerPath(Runner runner) =>
        Path.Combine(runners.Paths.ToolsRoot, "umu-runtime", $"{RequiredRuntime(runner.Path)}.ready");

    private async Task PrepareAsync(Runner runner, ITaskContext ctx)
    {
        if (runners.Umu().Origin == ToolOrigin.Missing)
        {
            ctx.Log("Installing umu-launcher");
            await installer.InstallUmuAsync(ctx).ConfigureAwait(false);
        }

        var umu = runners.Umu().Path ?? throw new RunnerException(LocalizableText.Of("Runner.Error.UmuMissing"));

        // UMU_NO_PROTON runs a host command in the runtime Proton needs: the runtime is downloaded
        // or updated and the container started once (which also generates missing locales), without
        // touching any prefix.
        ctx.ReportProgress(null, LocalizableText.Of("Task.Step.DownloadingRuntime"));
        ctx.Log($"Preparing the Steam Linux Runtime for {runner.DisplayName} with {umu}");
        var result = await processes.RunAsync(
            Net.NetworkProxy.Apply(
                new ProcessSpec
                {
                    Command = [umu, "true"],
                    EnvironmentSet = new Dictionary<string, string>
                    {
                        ["UMU_NO_PROTON"] = "1",
                        ["PROTONPATH"] = runner.Path,
                        ["GAMEID"] = "umu-default",
                    },
                },
                settings.Current.Network),
            ctx.Log,
            ctx.CancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new RunnerException(LocalizableText.Of("Runner.Error.UmuRuntime", ("code", result.ExitCode)));
        }

        var marker = MarkerPath(runner);
        Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
        await File.WriteAllTextAsync(marker, DateTimeOffset.UtcNow.ToString("O"), ctx.CancellationToken).ConfigureAwait(false);
        var runtime = RequiredRuntime(runner.Path);
        LogReady(runtime, umu);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Steam Linux Runtime {Runtime} is ready for umu ({Umu})")]
    private partial void LogReady(string runtime, string umu);
}
