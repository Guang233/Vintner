using Microsoft.Extensions.Logging;
using Vintner.Core.Detection;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Prefixes;
using Vintner.Core.Tasks;

namespace Vintner.Core.Installation;

/// <summary>Runs installers on this platform: in a Wine prefix on Linux, directly on Windows.</summary>
public interface IInstallerHost
{
    /// <summary>Snapshots of the place the installer writes to.</summary>
    IInstallEnvironment CreateEnvironment(Prefix? prefix);

    /// <summary>Creates the prefix if needed, so its default content is not mistaken for the installation.</summary>
    Task PrepareAsync(Prefix? prefix, ITaskContext context);

    /// <summary>Runs the installer and waits until it and its children exit; returns the exit code if known.</summary>
    Task<int?> RunAsync(Prefix? prefix, string installer, ITaskContext context);
}

/// <summary>One run of an installer, from the first snapshot to the chosen executable.</summary>
public sealed class InstallSession
{
    internal InstallSession(string installer, Prefix? prefix, IInstallEnvironment environment)
    {
        Installer = installer;
        Prefix = prefix;
        Environment = environment;
    }

    public string Installer { get; }

    public Prefix? Prefix { get; }

    public IInstallEnvironment Environment { get; }

    /// <summary>The background task running the installer.</summary>
    public BackgroundTask Task { get; internal set; } = null!;

    internal InstallSnapshot? Before { get; set; }

    /// <summary>A title guessed from the installer file and folder names.</summary>
    public string SuggestedTitle => GameTitleGuesser.Guess(Installer, Path.GetDirectoryName(Installer) ?? Installer);
}

/// <summary>
/// The installation flow (docs/modules/04-installation.md §3): snapshot, run the installer,
/// snapshot again, rank what appeared, then add the chosen program as a game.
/// </summary>
public sealed partial class InstallerService(
    IInstallerHost host,
    ITaskQueue tasks,
    LibraryService library,
    ILogger<InstallerService> logger,
    PrefixService? prefixes = null)
{
    private readonly ILogger<InstallerService> _logger = logger;

    /// <summary>Starts the installer as a background task. Cancelling the task means "installation finished".</summary>
    public InstallSession Start(string installer, Prefix? prefix)
    {
        ArgumentNullException.ThrowIfNull(installer);
        var session = new InstallSession(Path.GetFullPath(installer), prefix, host.CreateEnvironment(prefix));
        session.Task = tasks.Enqueue(new BackgroundTaskRequest
        {
            Title = LocalizableText.Of("Task.Install", ("name", Path.GetFileName(installer))),
            Locks = prefix is null ? [] : ["prefix:" + prefix.Id],
            Work = async ctx =>
            {
                await host.PrepareAsync(prefix, ctx).ConfigureAwait(false);
                ctx.ReportProgress(null, LocalizableText.Of("Task.Step.Snapshot"));
                session.Before = await Task.Run(session.Environment.Capture, ctx.CancellationToken).ConfigureAwait(false);
                ctx.ReportProgress(null, LocalizableText.Of("Task.Step.RunningInstaller"));
                var exitCode = await host.RunAsync(prefix, session.Installer, ctx).ConfigureAwait(false);
                ctx.Log($"Installer exited with code {exitCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"}.");
            },
        });
        LogStarted(session.Installer, prefix?.Path);
        return session;
    }

    /// <summary>Compares the snapshots once the installer finished (or the user said so).</summary>
    public async Task<IReadOnlyList<InstallCandidate>> AnalyzeAsync(InstallSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.Before is not { } before)
        {
            return [];
        }

        var after = await Task.Run(session.Environment.Capture, cancellationToken).ConfigureAwait(false);
        var result = InstallAnalyzer.Analyze(before, after, session.Environment, OperatingSystem.IsWindows());
        LogAnalyzed(result.Count);
        return result;
    }

    /// <summary>Adds the chosen program as a game using the installation prefix.</summary>
    public async Task<Game> AddGameAsync(InstallSession session, InstallCandidate candidate, string title, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(candidate);
        var info = ExecutableInspector.Inspect(candidate.Executable);
        var game = await library.AddAsync(new AddGameRequest
        {
            Title = title,
            Kind = GameDetector.KindFor(info, OperatingSystem.IsWindows()),
            InstallDirectory = candidate.InstallDirectory,
            MainExecutable = candidate.Executable,
            Arguments = candidate.Arguments,
        }, cancellationToken).ConfigureAwait(false);

        if (session.Prefix is { } prefix && prefixes is not null)
        {
            await prefixes.AttachAsync(prefix, game, cancellationToken).ConfigureAwait(false);
        }

        return game;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Running installer {Installer} (prefix {Prefix})")]
    private partial void LogStarted(string installer, string? prefix);

    [LoggerMessage(Level = LogLevel.Information, Message = "Installation produced {Count} candidate(s)")]
    private partial void LogAnalyzed(int count);
}
