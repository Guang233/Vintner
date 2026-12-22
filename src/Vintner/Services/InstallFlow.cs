using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Vintner.Core.Games;
using Vintner.Core.Installation;
using Vintner.Core.Localization;
using Vintner.Core.Prefixes;
using Vintner.Core.Settings;
using Vintner.Core.Tasks;
using Vintner.Localization;
using Vintner.ViewModels.Dialogs;

namespace Vintner.Services;

/// <summary>Opens the installer and archive dialogs and connects them to the library (docs/modules/04-installation.md).</summary>
public sealed class InstallFlow(
    UiShell shell,
    InstallerService installer,
    IGameArchiveService archives,
    IDiscImageService discs,
    ISettingsService settings,
    ITaskQueue tasks,
    IServiceProvider services)
{
    public UiShell Shell => shell;

    public InstallerService Installer => installer;

    public IGameArchiveService Archives => archives;

    public ISettingsService Settings => settings;

    /// <summary>Prefixes exist on Linux only.</summary>
    public PrefixService? Prefixes => services.GetService<PrefixService>();

    /// <summary>Templates exist where prefixes do.</summary>
    public PrefixTemplateService? Templates => services.GetService<PrefixTemplateService>();

    /// <summary>Raised after a game was added by an installer, to open its details.</summary>
    public event EventHandler<Game>? GameAdded;

    public bool IsArchive(string path) => File.Exists(path) && archives.IsArchive(path);

    /// <summary>Default folder for extracted and installed games.</summary>
    public string GamesDirectory => settings.Current.Install.GamesDirectory is { Length: > 0 } configured
        ? configured
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games");

    public void ShowInstaller(string path, DiscInspection? disc = null) =>
        shell.ShowDialog(dialog => new InstallDialogViewModel(dialog, this, path, disc));

    public bool IsDiscImage(string path) => discs.IsDiscImage(path);

    /// <summary>Runs the installer of a disc, or copies the game when the disc has none.</summary>
    /// <param name="path">An archive or a disc image.</param>
    /// <param name="extracted">See <see cref="ShowArchive"/>.</param>
    public async Task OpenArchiveAsync(string path, Func<string, Task> extracted)
    {
        if (discs.IsDiscImage(path))
        {
            try
            {
                if (await discs.InspectAsync(path) is { Installers.Count: > 0 } disc)
                {
                    ShowInstaller(path, disc);
                    return;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                shell.Error(Format.Text("Archive.Invalid", ("detail", ex.Message)));
                return;
            }
        }

        ShowArchive(path, extracted);
    }

    /// <param name="path">The archive.</param>
    /// <param name="extracted">Called on the UI thread with the extracted game folder.</param>
    public void ShowArchive(string path, Func<string, Task> extracted) =>
        shell.ShowDialog(dialog => new ArchiveDialogViewModel(dialog, this, path, extracted));

    internal void OnGameAdded(Game game)
    {
        shell.Success(Format.Text("Library.Added", ("title", game.Title)));
        GameAdded?.Invoke(this, game);
    }

    /// <summary>Extracts in the background; deletes the archive afterwards when asked to.</summary>
    internal BackgroundTask Extract(string archive, string destination, string gameDirectory, string encoding, string? password, bool deleteArchive, Func<string, Task> extracted) =>
        tasks.Enqueue(new BackgroundTaskRequest
        {
            Title = LocalizableText.Of("Task.Extract", ("name", Path.GetFileName(archive))),
            Work = async ctx =>
            {
                var progress = new Progress<double>(p => ctx.ReportProgress(p));
                await archives.ExtractAsync(archive, destination, encoding, password, progress, ctx.CancellationToken).ConfigureAwait(false);
                if (deleteArchive)
                {
                    foreach (var part in ArchiveParts(archive))
                    {
                        File.Delete(part);
                    }
                }

                await Dispatcher.UIThread.InvokeAsync(() => extracted(gameDirectory));
            },
        });

    /// <summary>All files of a multi-volume set (<c>.part1.rar</c>, <c>.7z.001</c>, <c>.z01</c>…).</summary>
    internal static IEnumerable<string> ArchiveParts(string archive)
    {
        var directory = Path.GetDirectoryName(archive)!;
        var name = Path.GetFileName(archive);
        var stem = VolumeStem(name);
        return Directory.EnumerateFiles(directory).Where(f => f == archive || (stem is not null && VolumeStem(Path.GetFileName(f)) == stem));
    }

    private static string? VolumeStem(string name)
    {
        var lower = name.ToLowerInvariant();
        var part = lower.LastIndexOf(".part", StringComparison.Ordinal);
        if (part > 0 && lower.EndsWith(".rar", StringComparison.Ordinal))
        {
            return lower[..part];
        }

        var dot = lower.LastIndexOf('.');
        return dot > 0 && lower[(dot + 1)..].All(char.IsAsciiDigit) ? lower[..dot] : null;
    }
}
