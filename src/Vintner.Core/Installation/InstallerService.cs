using Microsoft.Extensions.Logging;
using Vintner.Core.Detection;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Localization;
using Vintner.Core.Platform;
using Vintner.Core.Prefixes;
using Vintner.Core.Runners;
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

    /// <summary>Shows the folder with a disc's files as a CD drive; returns the drive (<c>d:</c>), or null without one.</summary>
    Task<string?> InsertDiscAsync(Prefix? prefix, string folder, string label, ITaskContext context) => Task.FromResult<string?>(null);

    /// <summary>Removes a drive <see cref="InsertDiscAsync"/> made. Also called after a cancellation.</summary>
    Task EjectDiscAsync(Prefix? prefix, string drive, ITaskContext context) => Task.CompletedTask;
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
    PrefixService? prefixes = null,
    IDiscImageService? discs = null,
    IAppPaths? paths = null)
{
    /// <summary>Kept free on the drive the disc is copied to.</summary>
    private const long SpareBytes = 256L << 20;

    private int _openDiscs;

    private readonly ILogger<InstallerService> _logger = logger;

    /// <summary>Starts the installer as a background task. Cancelling the task means "installation finished".</summary>
    /// <param name="installer">The installer, or the image of a disc with one.</param>
    /// <param name="prefix">Where to install (Linux).</param>
    /// <param name="discProgram">The program of the disc to run; null for the best one.</param>
    public InstallSession Start(string installer, Prefix? prefix, string? discProgram = null)
    {
        ArgumentNullException.ThrowIfNull(installer);
        var session = new InstallSession(Path.GetFullPath(installer), prefix, host.CreateEnvironment(prefix));
        session.Task = tasks.Enqueue(new BackgroundTaskRequest
        {
            Title = LocalizableText.Of("Task.Install", ("name", Path.GetFileName(installer))),
            Locks = prefix is null ? [] : ["prefix:" + prefix.Id],
            Work = async ctx =>
            {
                if (discs?.IsDiscImage(session.Installer) == true && paths is not null)
                {
                    await RunDiscAsync(session, discs, Path.Combine(paths.CacheDirectory, "discs"), discProgram, ctx).ConfigureAwait(false);
                }
                else
                {
                    await host.PrepareAsync(prefix, ctx).ConfigureAwait(false);
                    await RunAsync(session, session.Installer, ctx).ConfigureAwait(false);
                }
            },
        });
        LogStarted(session.Installer, prefix?.Path);
        return session;
    }

    private async Task RunAsync(InstallSession session, string program, ITaskContext ctx)
    {
        ctx.ReportProgress(null, LocalizableText.Of("Task.Step.Snapshot"));
        session.Before = await Task.Run(session.Environment.Capture, ctx.CancellationToken).ConfigureAwait(false);
        ctx.ReportProgress(null, LocalizableText.Of("Task.Step.RunningInstaller"));
        var exitCode = await host.RunAsync(session.Prefix, program, ctx).ConfigureAwait(false);
        ctx.Log($"Installer exited with code {exitCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"}.");
    }

    /// <summary>
    /// Copies the disc's files to a temporary folder, shows it as a CD drive while the installer
    /// runs, and deletes the copy (docs/modules/04-installation.md §5).
    /// </summary>
    private async Task RunDiscAsync(InstallSession session, IDiscImageService images, string directory, string? program, ITaskContext ctx)
    {
        var folder = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        string? drive = null;
        if (Interlocked.Increment(ref _openDiscs) == 1 && Directory.Exists(directory))
        {
            // Left behind when Vintner was killed during an installation.
            Directory.Delete(directory, recursive: true);
        }

        try
        {
            ctx.ReportProgress(null, LocalizableText.Of("Task.Step.ReadingDisc"));
            var disc = await images.InspectAsync(session.Installer, ctx.CancellationToken).ConfigureAwait(false);
            program ??= disc.Installers.Count > 0 ? disc.Installers[0] : throw new RunnerException(LocalizableText.Of("Install.Error.NoInstaller"));
            Directory.CreateDirectory(folder);
            if (new DriveInfo(folder).AvailableFreeSpace < disc.TotalSize + SpareBytes)
            {
                throw new RunnerException(LocalizableText.Of(
                    "Install.Error.DiscSpace", ("path", directory), ("size", $"{(disc.TotalSize + SpareBytes) / (double)(1L << 30):0.0} GB")));
            }

            ctx.Log($"Disc \"{disc.Label}\": {disc.Files.Count} files, {disc.TotalSize} bytes; installers: {string.Join(", ", disc.Installers)}");
            await images.ExtractAsync(
                session.Installer, folder, new Progress<double>(p => ctx.ReportProgress(p, LocalizableText.Of("Task.Step.ReadingDisc"))), ctx.CancellationToken).ConfigureAwait(false);
            await host.PrepareAsync(session.Prefix, ctx).ConfigureAwait(false);
            drive = await host.InsertDiscAsync(session.Prefix, folder, disc.Label, ctx).ConfigureAwait(false);
            await RunAsync(session, Path.Combine(folder, program), ctx).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                if (drive is not null)
                {
                    await host.EjectDiscAsync(session.Prefix, drive, ctx).ConfigureAwait(false);
                }

                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The installation itself is done; the copy is deleted before the next disc.
                LogDiscKept(ex, folder);
            }

            Interlocked.Decrement(ref _openDiscs);
        }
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "The temporary copy of a disc could not be deleted: {Folder}")]
    private partial void LogDiscKept(Exception ex, string folder);

    [LoggerMessage(Level = LogLevel.Information, Message = "Installation produced {Count} candidate(s)")]
    private partial void LogAnalyzed(int count);
}
