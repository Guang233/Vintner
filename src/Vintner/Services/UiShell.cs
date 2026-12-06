using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Notifications;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.Logging;
using SukiUI.Dialogs;
using SukiUI.Toasts;
using Vintner.Core.Localization;
using Vintner.Core.Platform;
using Vintner.Localization;
using Vintner.ViewModels.Dialogs;

namespace Vintner.Services;

/// <summary>
/// UI plumbing used by view models: file pickers, dialogs, toasts and opening folders.
/// Keeps view models free of window/TopLevel references.
/// </summary>
public sealed partial class UiShell(ISukiToastManager toasts, ISukiDialogManager dialogs, ILogger<UiShell> logger, IAppPaths paths)
{
    /// <summary>Failed fire-and-forget operations (<see cref="TaskExtensions.Forget"/>) are shown here.</summary>
    public void AttachAsErrorReporter() => TaskExtensions.Report = Error;

    private static TopLevel? MainTopLevel =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } window } ? window : null;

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

    /// <summary>The application log (docs/02-architecture.md §6.6: errors come with a "view log" entry).</summary>
    public void ShowLog() => ShowDialog(dialog => new LogViewerDialogViewModel(dialog, paths, this));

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

    /// <summary>Shows a dialog whose content is the view model created by <paramref name="create"/>.</summary>
    public void ShowDialog(Func<ISukiDialog, object> create) =>
        dialogs.CreateDialog().WithViewModel(create).TryShow();

    public void Success(string message) => Toast(message, null, NotificationType.Success, 4);

    public void Info(string message) => Toast(message, null, NotificationType.Information, 5);

    /// <summary>A warning with a "view log" button.</summary>
    public void Warning(string title, string? detail = null) => Toast(title, detail, NotificationType.Warning, 15, withLogButton: true);

    /// <summary>Shows an error with a "view log" button; it is also written to the application log.</summary>
    public void Error(string title, string? detail = null)
    {
        LogShown(title, detail);
        Toast(title, detail, NotificationType.Error, 10, withLogButton: true);
    }

    public void Error(LocalizableText title, LocalizableText? detail = null) =>
        Error(Localizer.Instance.Format(title), detail is null ? null : Localizer.Instance.Format(detail));

    /// <summary>Shows an operation failure; user-facing messages are localized.</summary>
    public void Error(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        LogException(exception);
        Toast(Localizer.Instance["Common.OperationFailed"], Describe(exception), NotificationType.Error, 10, withLogButton: true);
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

    private void Toast(string title, string? content, NotificationType type, int seconds, bool withLogButton = false)
    {
        var builder = toasts.CreateToast().WithTitle(title).OfType(type);
        if (!string.IsNullOrEmpty(content))
        {
            builder = builder.WithContent(content);
        }

        if (withLogButton)
        {
            builder = builder.WithActionButton(Localizer.Instance["Log.View"], _ => ShowLog(), dismissOnClick: true);
        }

        builder.Dismiss().After(TimeSpan.FromSeconds(seconds)).Dismiss().ByClicking().Queue();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Shown to the user: {Title} {Detail}")]
    private partial void LogShown(string title, string? detail);

    [LoggerMessage(Level = LogLevel.Error, Message = "Operation failed")]
    private partial void LogException(Exception exception);
}
