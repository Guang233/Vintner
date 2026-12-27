using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.Logging;
using Vintner.Core.Diagnostics;
using Vintner.Core.Localization;
using Vintner.Core.Platform;
using Vintner.Localization;
using Vintner.Services.Shell;
using Vintner.ViewModels.Dialogs;

namespace Vintner.Services;

/// <summary>
/// UI plumbing used by view models: file pickers, dialogs, toasts and opening folders.
/// Keeps view models free of window/TopLevel references.
/// </summary>
public sealed partial class UiShell(ToastManager toasts, DialogManager dialogs, ILogger<UiShell> logger, IAppPaths paths)
{
    /// <summary>Failed fire-and-forget operations (<see cref="TaskExtensions.Forget"/>) are shown here.</summary>
    public void AttachAsErrorReporter() => TaskExtensions.Report = Error;

    private static TopLevel? MainTopLevel =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } window } ? window : null;

    /// <summary>The size in pixels of the screen Vintner is on; null when it is not known.</summary>
    public static (int Width, int Height)? ScreenSize()
    {
        var bounds = MainTopLevel is Window window ? window.Screens.ScreenFromWindow(window)?.Bounds : null;
        return DisplaySize.Native(bounds is { } b ? (b.Width, b.Height) : null);
    }

    public static async Task<string?> PickFileAsync(string titleKey)
    {
        if (MainTopLevel?.StorageProvider is not { CanOpen: true } storage)
        {
            return null;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Localizer.Instance[titleKey],
            AllowMultiple = false,
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    /// <returns>The chosen path, or null when cancelled.</returns>
    public static async Task<string?> SaveFileAsync(string titleKey, string suggestedName)
    {
        if (MainTopLevel?.StorageProvider is not { CanSave: true } storage)
        {
            return null;
        }

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Localizer.Instance[titleKey],
            SuggestedFileName = suggestedName,
        });
        return file?.TryGetLocalPath();
    }

    public static async Task CopyAsync(string text)
    {
        if (MainTopLevel?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    /// <summary>Saves a zip of system information, settings and recent logs for a bug report.</summary>
    /// <returns>False when cancelled or failed.</returns>
    public async Task<bool> ExportDiagnosticsAsync()
    {
        var name = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"vintner-diagnostics-{DateTime.Now:yyyyMMdd-HHmm}.zip");
        if (await SaveFileAsync("Log.Export.Picker", name) is not { } path)
        {
            return false;
        }

        try
        {
            await Task.Run(() => Core.Diagnostics.DiagnosticsBundle.CreateAsync(paths, path, DateTimeOffset.Now));
            Success(Format.Text("Log.Export.Done", ("path", path)));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error(ex);
            return false;
        }
    }

    /// <summary>The application log (errors come with a "view log" entry).</summary>
    /// <param name="file">A log file or crash report to open instead of today's log.</param>
    public void ShowLog(string? file = null) =>
        ShowDialog(dialog => new LogViewerDialogViewModel(dialog, paths, this, Bootstrap.AppHost.Logs, file));

    /// <summary>The exception behind an error toast: message, type and stack trace, for copying into a bug report.</summary>
    public void ShowErrorDetails(Exception exception) =>
        ShowDialog(dialog => new ErrorDetailsDialogViewModel(dialog, exception, this));

    /// <summary>Told at startup when the previous run crashed or was killed.</summary>
    public void PreviousRunCrashed(string? crashReport)
    {
        toasts.Show(
            ToastKind.Warning,
            Localizer.Instance["Log.Crashed.Title"],
            Localizer.Instance[crashReport is null ? "Log.Crashed.Detail" : "Log.Crashed.Report"],
            [new ToastAction(Localizer.Instance[crashReport is null ? "Log.View" : "Log.ViewCrash"], () => ShowLog(crashReport))],
            TimeSpan.FromSeconds(20));
    }

    public static async Task<IReadOnlyList<string>> PickFilesAsync(string titleKey)
    {
        if (MainTopLevel?.StorageProvider is not { CanOpen: true } storage)
        {
            return [];
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Localizer.Instance[titleKey],
            AllowMultiple = true,
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    public static async Task<string?> PickFolderAsync(string titleKey)
    {
        if (MainTopLevel?.StorageProvider is not { CanPickFolder: true } storage)
        {
            return null;
        }

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Localizer.Instance[titleKey],
            AllowMultiple = false,
        });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    private static readonly AsyncLocal<bool> RevealFlag = new();

    /// <summary>
    /// Raised when a warning or an error comes from something started with
    /// <see cref="RevealProblems"/> (a game launched from the tray): the window should come back,
    /// or the message would wait unseen in a hidden window.
    /// </summary>
    public event EventHandler? RevealRequested;

    /// <summary>
    /// Warnings and errors from the work that follows (in this async flow) bring the window
    /// back (<see cref="RevealRequested"/>). Dispose to stop.
    /// </summary>
    public static IDisposable RevealProblems()
    {
        var previous = RevealFlag.Value;
        RevealFlag.Value = true;
        return new Restore(() => RevealFlag.Value = previous);
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    private void Revealed(ToastKind kind)
    {
        if (RevealFlag.Value && kind is ToastKind.Warning or ToastKind.Error)
        {
            RevealRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Shows a dialog whose content is the view model created by <paramref name="create"/>.</summary>
    public void ShowDialog(Func<IDialog, object> create) => dialogs.Show(create);

    public void Success(string message) => Toast(message, null, ToastKind.Success, 4);

    public void Info(string message) => Toast(message, null, ToastKind.Info, 5);

    /// <summary>News with an action, shown long enough to use it.</summary>
    public void Info(string title, string? detail, string actionLabel, Action action) =>
        toasts.Show(ToastKind.Info, title, detail, [new ToastAction(actionLabel, action)], TimeSpan.FromSeconds(15));

    /// <summary>A warning with a "view log" button.</summary>
    public void Warning(string title, string? detail = null) => Toast(title, detail, ToastKind.Warning, 15, withLogButton: true);

    /// <summary>A warning with its own action (e.g. "view the launch log").</summary>
    public void Warning(string title, string? detail, string actionLabel, Action action)
    {
        LogShown(title, detail);
        toasts.Show(ToastKind.Warning, title, detail, [new ToastAction(actionLabel, action)], TimeSpan.FromSeconds(20));
        Revealed(ToastKind.Warning);
    }

    /// <summary>Shows an error with a "view log" button; it is also written to the application log.</summary>
    public void Error(string title, string? detail = null)
    {
        LogShown(title, detail);
        Toast(title, detail, ToastKind.Error, 10, withLogButton: true);
    }

    /// <summary>An error with a button to where it can be fixed.</summary>
    public void Error(string title, string? detail, string actionLabel, Action action)
    {
        LogShown(title, detail);
        toasts.Show(ToastKind.Error, title, detail, [new ToastAction(actionLabel, action)], TimeSpan.FromSeconds(20));
        Revealed(ToastKind.Error);
    }

    public void Error(LocalizableText title, LocalizableText? detail = null) =>
        Error(Localizer.Instance.Format(title), detail is null ? null : Localizer.Instance.Format(detail));

    /// <summary>Shows an operation failure; user-facing messages are localized.</summary>
    public void Error(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var message = Describe(exception);
        LogException(exception, message);
        toasts.Show(
            ToastKind.Error,
            Localizer.Instance["Common.OperationFailed"],
            message,
            [
                new ToastAction(Localizer.Instance["Error.Details"], () => ShowErrorDetails(exception)),
                new ToastAction(Localizer.Instance["Log.View"], () => ShowLog()),
            ],
            TimeSpan.FromSeconds(15));
        Revealed(ToastKind.Error);
    }

    /// <summary>The localized message of an exception, or its technical message.</summary>
    public static string? Describe(Exception? exception) => exception switch
    {
        null => null,
        IHasUserMessage { UserMessage: { } message } => Localizer.Instance.Format(message),
        _ => exception.Message,
    };

    public static void OpenFolder(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true })?.Dispose();
    }

    /// <summary>Opens a web page in the default browser, or a <c>steam://</c> link in Steam.</summary>
    public static void OpenUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "steam")
        {
            Process.Start(new ProcessStartInfo { FileName = uri.AbsoluteUri, UseShellExecute = true })?.Dispose();
        }
    }

    private void Toast(string title, string? content, ToastKind kind, int seconds, bool withLogButton = false)
    {
        toasts.Show(kind, title, content, withLogButton ? [new ToastAction(Localizer.Instance["Log.View"], () => ShowLog())] : null, TimeSpan.FromSeconds(seconds));
        Revealed(kind);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Shown to the user: {Title} {Detail}")]
    private partial void LogShown(string title, string? detail);

    [LoggerMessage(Level = LogLevel.Error, Message = "Shown to the user as an error: {Message}")]
    private partial void LogException(Exception exception, string? message);
}
