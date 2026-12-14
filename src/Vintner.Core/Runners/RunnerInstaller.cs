using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Vintner.Core.Localization;
using Vintner.Core.Net;
using Vintner.Core.Tasks;

namespace Vintner.Core.Runners;

/// <summary>
/// Downloads, verifies and installs runners and tools as background tasks
/// (docs/modules/02-runners.md §4, §9; docs/modules/03-prefix.md §5.1).
/// </summary>
public sealed partial class RunnerInstaller
{
    private readonly RunnerService _runners;
    private readonly IReleaseClient _releases;
    private readonly IFileDownloader _downloader;
    private readonly IArchiveExtractor _extractor;
    private readonly ITaskQueue _tasks;
    private readonly TimeProvider _time;
    private readonly ILogger<RunnerInstaller> _logger;

    public RunnerInstaller(
        RunnerService runners,
        IReleaseClient releases,
        IFileDownloader downloader,
        IArchiveExtractor extractor,
        ITaskQueue tasks,
        TimeProvider time,
        ILogger<RunnerInstaller> logger)
    {
        _runners = runners;
        _releases = releases;
        _downloader = downloader;
        _extractor = extractor;
        _tasks = tasks;
        _time = time;
        _logger = logger;
    }

    private RunnerPaths Paths => _runners.Paths;

    public BackgroundTask EnqueueInstall(RunnerSource source, ReleaseInfo release, string variantId) =>
        _tasks.Enqueue(new BackgroundTaskRequest
        {
            Title = LocalizableText.Of("Task.InstallRunner", ("name", release.Tag)),
            Locks = ["runner:" + release.Tag],
            Work = ctx => InstallAsync(source, release, variantId, ctx),
        });

    public BackgroundTask EnqueueInstallUmu() =>
        _tasks.Enqueue(new BackgroundTaskRequest
        {
            Title = LocalizableText.Of("Task.InstallTool", ("name", "umu-launcher")),
            Locks = ["tool:umu"],
            Work = InstallUmuAsync,
        });

    public BackgroundTask EnqueueInstallWinetricks() =>
        _tasks.Enqueue(new BackgroundTaskRequest
        {
            Title = LocalizableText.Of("Task.InstallTool", ("name", "winetricks")),
            Locks = ["tool:winetricks"],
            Work = InstallWinetricksAsync,
        });

    /// <returns>The installed runner directory.</returns>
    public async Task<string> InstallAsync(RunnerSource source, ReleaseInfo release, string variantId, ITaskContext ctx)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(ctx);
        var asset = source.FindAsset(release, variantId)
                    ?? throw new RunnerException(LocalizableText.Of("Runner.Error.NoAsset", ("variant", variantId), ("tag", release.Tag)));

        var archive = await DownloadAsync(asset, ctx).ConfigureAwait(false);
        if (source.FindChecksumAsset(release, asset) is { } checksumAsset && source.Checksum is { } spec)
        {
            ctx.ReportProgress(null, LocalizableText.Of("Task.Step.Verifying"));
            var text = await _downloader.GetStringAsync(checksumAsset.DownloadUrl, ctx.CancellationToken).ConfigureAwait(false);
            var expected = RunnerSources.FindChecksum(text, asset.Name)
                           ?? throw new RunnerException(LocalizableText.Of("Runner.Error.ChecksumMissing", ("file", asset.Name)));
            await VerifyAsync(archive, spec.Algorithm, expected, ctx).ConfigureAwait(false);
            ctx.Log($"Checksum OK ({spec.Algorithm})");
        }
        else if (asset.Sha256 is { } digest)
        {
            ctx.ReportProgress(null, LocalizableText.Of("Task.Step.Verifying"));
            await VerifyAsync(archive, "sha256", digest, ctx).ConfigureAwait(false);
            ctx.Log("Checksum OK (sha256 from the release host)");
        }
        else
        {
            ctx.Log("No checksum published for this asset; skipping verification.");
        }

        var typeDir = source.Component is { } component
            ? Path.Combine(Paths.ComponentsRoot, ComponentLayout.DirectoryName(component))
            : Path.Combine(Paths.ManagedRoot, source.Type == RunnerType.Proton ? "proton" : "wine");
        var target = await ExtractAndPlaceAsync(archive, typeDir, top =>
        {
            var valid = source.Component is not null
                ? ComponentLayout.IsValid(top)
                : source.Type == RunnerType.Proton
                    ? RunnerDiscovery.TryProton(top, RunnerOrigin.Managed) is not null
                    : RunnerDiscovery.TryWine(top, RunnerOrigin.Managed) is not null;
            if (!valid)
            {
                throw new RunnerException(LocalizableText.Of("Runner.Error.InvalidArchive", ("file", asset.Name)));
            }
        }, ctx).ConfigureAwait(false);

        var marker = new InstalledMarker(source.Id, release.Tag, variantId, asset.Name, _time.GetUtcNow());
        await File.WriteAllTextAsync(Path.Combine(target, RunnerDiscovery.InstalledMarker), JsonSerializer.Serialize(marker), ctx.CancellationToken)
            .ConfigureAwait(false);
        File.Delete(archive);

        LogInstalled(release.Tag, target);
        ctx.Log($"Installed to {target}");
        _runners.Refresh();
        return target;
    }

    public async Task InstallUmuAsync(ITaskContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var release = (await _releases.GetReleasesAsync(RunnerService.UmuRepository, ctx.CancellationToken).ConfigureAwait(false))
            .FirstOrDefault(r => !r.IsPrerelease)
            ?? throw new RunnerException(LocalizableText.Of("Runner.Error.NoRelease", ("name", "umu-launcher")));
        var asset = release.Assets.FirstOrDefault(a => a.Name.EndsWith("-zipapp.tar", StringComparison.Ordinal))
                    ?? throw new RunnerException(LocalizableText.Of("Runner.Error.NoAsset", ("variant", "zipapp"), ("tag", release.Tag)));

        var archive = await DownloadAsync(asset, ctx).ConfigureAwait(false);
        var staging = Path.Combine(Paths.ToolsRoot, ".staging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            ctx.ReportProgress(null, LocalizableText.Of("Task.Step.Extracting"));
            await _extractor.ExtractAsync(archive, staging, ctx.CancellationToken).ConfigureAwait(false);
            var umuRun = Directory.EnumerateFiles(staging, "umu-run", SearchOption.AllDirectories).FirstOrDefault()
                         ?? throw new RunnerException(LocalizableText.Of("Runner.Error.InvalidArchive", ("file", asset.Name)));
            var target = Path.Combine(Paths.ToolsRoot, "umu");
            RunnerService.DeleteTree(target);
            Directory.Move(Path.GetDirectoryName(umuRun)!, target);
            await File.WriteAllTextAsync(Path.Combine(target, "VERSION"), release.Tag, ctx.CancellationToken).ConfigureAwait(false);
            MakeExecutable(Path.Combine(target, "umu-run"));
            ctx.Log($"umu-launcher {release.Tag} installed to {target}");
        }
        finally
        {
            RunnerService.DeleteTree(staging);
            File.Delete(archive);
        }

        _runners.Refresh();
    }

    public async Task InstallWinetricksAsync(ITaskContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var release = (await _releases.GetReleasesAsync(RunnerService.WinetricksRepository, ctx.CancellationToken).ConfigureAwait(false))
            .FirstOrDefault(r => !r.IsPrerelease)
            ?? throw new RunnerException(LocalizableText.Of("Runner.Error.NoRelease", ("name", "winetricks")));
        Directory.CreateDirectory(Paths.ToolsRoot);
        var target = Path.Combine(Paths.ToolsRoot, "winetricks");
        var url = new Uri($"https://raw.githubusercontent.com/{RunnerService.WinetricksRepository}/{release.Tag}/src/winetricks");
        ctx.Log($"Downloading {url}");
        await _downloader.DownloadAsync(url, target, null, ctx.CancellationToken).ConfigureAwait(false);
        MakeExecutable(target);
        ctx.Log($"winetricks {release.Tag} installed to {target}");
    }

    private async Task<string> DownloadAsync(ReleaseAsset asset, ITaskContext ctx)
    {
        Directory.CreateDirectory(Paths.DownloadsDirectory);
        var archive = Path.Combine(Paths.DownloadsDirectory, asset.Name);
        ctx.Log($"Downloading {asset.DownloadUrl}");
        ctx.ReportProgress(0, LocalizableText.Of("Task.Step.Downloading"));
        var progress = new Progress<(long Received, long? Total)>(p =>
        {
            var total = p.Total ?? (asset.Size > 0 ? asset.Size : null);
            ctx.ReportProgress(total is > 0 ? Math.Clamp((double)p.Received / total.Value, 0, 1) : null, LocalizableText.Of("Task.Step.Downloading"));
        });
        await _downloader.DownloadAsync(asset.DownloadUrl, archive, progress, ctx.CancellationToken).ConfigureAwait(false);
        return archive;
    }

    private static async Task VerifyAsync(string file, string algorithm, string expected, ITaskContext ctx)
    {
        await using var stream = File.OpenRead(file);
        var hash = algorithm.Equals("sha256", StringComparison.OrdinalIgnoreCase)
            ? await SHA256.HashDataAsync(stream, ctx.CancellationToken).ConfigureAwait(false)
            : await SHA512.HashDataAsync(stream, ctx.CancellationToken).ConfigureAwait(false);
        var actual = Convert.ToHexStringLower(hash);
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            File.Delete(file);
            throw new RunnerException(LocalizableText.Of("Runner.Error.ChecksumMismatch", ("file", Path.GetFileName(file))));
        }
    }

    /// <summary>Extracts into a staging directory, validates, then moves the single top-level directory into place.</summary>
    private async Task<string> ExtractAndPlaceAsync(string archive, string parent, Action<string> validate, ITaskContext ctx)
    {
        Directory.CreateDirectory(parent);
        var staging = Path.Combine(parent, ".staging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            ctx.ReportProgress(null, LocalizableText.Of("Task.Step.Extracting"));
            await _extractor.ExtractAsync(archive, staging, ctx.CancellationToken).ConfigureAwait(false);
            var entries = Directory.GetFileSystemEntries(staging);
            var top = entries.Length == 1 && Directory.Exists(entries[0]) ? entries[0] : staging;
            validate(top);

            var name = top == staging ? RunnerSource.ArchiveStem(Path.GetFileName(archive)) : Path.GetFileName(top);
            var target = Path.Combine(parent, name);
            if (Directory.Exists(target))
            {
                throw new RunnerException(LocalizableText.Of("Runner.Error.AlreadyInstalled", ("name", name)));
            }

            if (top == staging)
            {
                Directory.Move(staging, target);
            }
            else
            {
                Directory.Move(top, target);
            }

            return target;
        }
        finally
        {
            RunnerService.DeleteTree(staging);
        }
    }

    private static void MakeExecutable(string file)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(file, File.GetUnixFileMode(file) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        }
    }

    private sealed record InstalledMarker(string Source, string Tag, string Variant, string Asset, DateTimeOffset InstalledAt);

    [LoggerMessage(Level = LogLevel.Information, Message = "Installed runner {Tag} to {Path}")]
    private partial void LogInstalled(string tag, string path);
}
