using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Notifications;
using Avalonia.Platform.Storage;
using SukiUI.Dialogs;
using SukiUI.Toasts;
using Vintner.Core.Localization;
using Vintner.Localization;

namespace Vintner.Services;

/// <summary>
/// UI plumbing used by view models: file pickers, dialogs, toasts and opening folders.
/// Keeps view models free of window/TopLevel references.
/// </summary>
public sealed class UiShell(ISukiToastManager toasts, ISukiDialogManager dialogs)
{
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

    public void Error(string title, string? detail = null) => Toast(title, detail, NotificationType.Error, 10);

    public void Error(LocalizableText title, LocalizableText? detail = null) =>
        Error(Localizer.Instance.Format(title), detail is null ? null : Localizer.Instance.Format(detail));

    /// <summary>Shows an operation failure; user-facing messages are localized.</summary>
    public void Error(Exception exception) =>
        Error(Localizer.Instance["Common.OperationFailed"], Describe(exception));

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

    private void Toast(string title, string? content, NotificationType type, int seconds)
    {
        var builder = toasts.CreateToast().WithTitle(title).OfType(type);
        if (!string.IsNullOrEmpty(content))
        {
            builder = builder.WithContent(content);
        }

        builder.Dismiss().After(TimeSpan.FromSeconds(seconds)).Dismiss().ByClicking().Queue();
    }
}
