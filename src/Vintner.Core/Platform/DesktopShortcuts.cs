using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Vintner.Core.Games;
using Vintner.Core.Library;

namespace Vintner.Core.Platform;

public enum ShortcutLocation
{
    /// <summary>Linux applications menu / Windows Start menu.</summary>
    Menu,

    Desktop,
}

/// <summary>How to start Vintner from a shortcut: the executable and the arguments before the command.</summary>
public sealed record LauncherCommand(string Executable, IReadOnlyList<string> Arguments)
{
    private static readonly string[] AppImageVariables = ["APPIMAGE", "APPDIR", "ARGV0", "OWD"];

    /// <summary>The AppImage file Vintner was started from, if any.</summary>
    public static string? AppImage { get; private set; }

    /// <summary>
    /// Called first thing: remembers the AppImage and takes its variables out of the environment.
    /// The program itself runs from a mount that is gone when it exits, so shortcuts need the
    /// file; and games, some of them AppImages too, must not take Vintner's variables for theirs.
    /// </summary>
    public static void DetectAppImage()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        AppImage = FindAppImage(Environment.GetEnvironmentVariable, Environment.ProcessPath);
        if (AppImage is not null)
        {
            foreach (var variable in AppImageVariables)
            {
                Environment.SetEnvironmentVariable(variable, null);
            }
        }
    }

    /// <summary>The variables may also come from a terminal or launcher that is an AppImage itself.</summary>
    internal static string? FindAppImage(Func<string, string?> variable, string? process) =>
        variable("APPIMAGE") is { Length: > 0 } file && variable("APPDIR") is { Length: > 0 } mount
        && process?.StartsWith(mount.TrimEnd('/') + "/", StringComparison.Ordinal) == true
            ? file
            : null;

    /// <summary>The running Vintner (<c>dotnet Vintner.dll</c> during development).</summary>
    public static LauncherCommand Current()
    {
        if (AppImage is not null)
        {
            return new LauncherCommand(AppImage, []);
        }

        var process = Environment.ProcessPath ?? "vintner";
        var name = Path.GetFileNameWithoutExtension(process);
        return name.Equals("dotnet", StringComparison.OrdinalIgnoreCase) && Environment.GetCommandLineArgs() is [var dll, ..] && dll.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? new LauncherCommand(process, [Path.GetFullPath(dll)])
            : new LauncherCommand(process, []);
    }

    /// <summary>The executable and all arguments of Vintner started with <paramref name="command"/>.</summary>
    public IReadOnlyList<string> CommandLine(params IReadOnlyList<string> command) => [Executable, .. Arguments, .. command];
}

/// <summary>
/// Desktop shortcuts that launch a game through Vintner (docs/modules/01-library.md §5.2), so
/// launch settings apply and play time is recorded.
/// </summary>
public sealed partial class DesktopShortcuts
{
    private readonly ILogger<DesktopShortcuts> _logger;
    private readonly Func<LauncherCommand> _launcher;

    public DesktopShortcuts(ILogger<DesktopShortcuts> logger, LibraryService library, ShortcutDirectories? directories = null, Func<LauncherCommand>? launcher = null)
    {
        ArgumentNullException.ThrowIfNull(library);
        _logger = logger;
        Directories = directories ?? ShortcutDirectories.ForCurrentUser();
        _launcher = launcher ?? LauncherCommand.Current;

        // Shortcuts of removed games would no longer work.
        library.Changed += (_, change) =>
        {
            if (change.Kind == LibraryChangeKind.Removed)
            {
                Remove(change.GameId);
            }
        };
    }

    public ShortcutDirectories Directories { get; }

    public static bool UsesDesktopEntries => !OperatingSystem.IsWindows();

    public string PathFor(Game game, ShortcutLocation location)
    {
        ArgumentNullException.ThrowIfNull(game);
        var directory = location == ShortcutLocation.Menu ? Directories.Menu : Directories.Desktop;
        return UsesDesktopEntries
            ? Path.Combine(directory, $"vintner-{game.Id:N}.desktop")
            : Path.Combine(directory, SafeFileName(game.Title) + ".lnk");
    }

    public bool Exists(Game game, ShortcutLocation location) => File.Exists(PathFor(game, location));

    /// <param name="icon">A square PNG (Linux) or an .exe/.ico (Windows); null for a generic icon.</param>
    /// <returns>The shortcut file.</returns>
    public async Task<string> CreateAsync(Game game, ShortcutLocation location, string? icon, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        var path = PathFor(game, location);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var launcher = _launcher();
        if (UsesDesktopEntries)
        {
            await File.WriteAllTextAsync(path, DesktopEntry(game, launcher, icon), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                                           | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            }
        }
        else
        {
            await CreateWindowsLinkAsync(path, game, launcher, icon, cancellationToken).ConfigureAwait(false);
        }

        LogCreated(path, game.Title);
        return path;
    }

    /// <summary>Removes the game's shortcuts (both locations).</summary>
    public void Remove(Guid gameId)
    {
        foreach (var directory in new[] { Directories.Menu, Directories.Desktop })
        {
            try
            {
                if (!Directory.Exists(directory))
                {
                    continue;
                }

                var pattern = UsesDesktopEntries ? $"vintner-{gameId:N}.desktop" : "*.lnk";
                foreach (var file in Directory.EnumerateFiles(directory, pattern))
                {
                    // Shell links store their arguments (".. launch <id>") in UTF-16.
                    if (UsesDesktopEntries || File.ReadAllBytes(file).AsSpan().IndexOf(Encoding.Unicode.GetBytes(gameId.ToString())) >= 0)
                    {
                        File.Delete(file);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogRemoveFailed(ex, gameId, directory);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Created shortcut {Path} for {Game}")]
    private partial void LogCreated(string path, string game);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not remove shortcuts of {Game} in {Directory}")]
    private partial void LogRemoveFailed(Exception exception, Guid game, string directory);

    /// <summary>A freedesktop.org desktop entry starting <c>vintner launch &lt;id&gt;</c>.</summary>
    public static string DesktopEntry(Game game, LauncherCommand launcher, string? icon)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(launcher);
        var exec = launcher.CommandLine("launch", game.Id.ToString());
        var sb = new StringBuilder();
        sb.Append("[Desktop Entry]\n");
        sb.Append("Type=Application\n");
        sb.Append("Name=").Append(EscapeValue(game.Title)).Append('\n');
        sb.Append("Comment=").Append(EscapeValue(game.Title)).Append(" (Vintner)\n");
        sb.Append("Exec=").Append(string.Join(' ', exec.Select(QuoteExecArgument))).Append('\n');
        sb.Append("Icon=").Append(EscapeValue(icon ?? "applications-games")).Append('\n');
        sb.Append("Terminal=false\n");
        sb.Append("Categories=Game;\n");
        sb.Append("StartupNotify=true\n");
        sb.Append("X-Vintner-Game=").Append(game.Id).Append('\n');
        return sb.ToString();
    }

    /// <summary>Quotes an <c>Exec</c> argument per the Desktop Entry Specification.</summary>
    public static string QuoteExecArgument(string argument)
    {
        ArgumentNullException.ThrowIfNull(argument);
        var escaped = argument.Replace("%", "%%", StringComparison.Ordinal);
        if (escaped.Length > 0 && !escaped.Any(c => char.IsWhiteSpace(c) || c is '"' or '\'' or '\\' or '>' or '<' or '~' or '|' or '&' or ';' or '$' or '*' or '?' or '#' or '(' or ')' or '`'))
        {
            return escaped;
        }

        var sb = new StringBuilder("\"");
        foreach (var c in escaped)
        {
            if (c is '"' or '`' or '$' or '\\')
            {
                sb.Append('\\');
            }

            sb.Append(c);
        }

        // In a desktop file, backslashes are themselves escaped in string values.
        return sb.Append('"').ToString().Replace("\\", "\\\\", StringComparison.Ordinal);
    }

    private static string EscapeValue(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", string.Empty, StringComparison.Ordinal);

    private static string SafeFileName(string title)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']).ToHashSet();
        var name = new string(title.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        return name.Length == 0 ? "Game" : name;
    }

    /// <summary>Uses WScript.Shell, which writes complete shell links.</summary>
    private static async Task CreateWindowsLinkAsync(string path, Game game, LauncherCommand launcher, string? icon, CancellationToken cancellationToken)
    {
        static string Quote(string s) => "'" + s.Replace("'", "''", StringComparison.Ordinal) + "'";
        var arguments = string.Join(' ', launcher.Arguments.Select(a => $"\"{a}\"").Append("launch").Append(game.Id.ToString()));
        var script = $"$s=(New-Object -ComObject WScript.Shell).CreateShortcut({Quote(path)});" +
                     $"$s.TargetPath={Quote(launcher.Executable)};$s.Arguments={Quote(arguments)};" +
                     $"$s.WorkingDirectory={Quote(Path.GetDirectoryName(launcher.Executable) ?? string.Empty)};" +
                     $"$s.Description={Quote(game.Title)};" +
                     (icon is null ? string.Empty : $"$s.IconLocation={Quote(icon + ",0")};") +
                     "$s.Save()";
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new IOException("powershell.exe could not be started.");
        var error = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (process.ExitCode != 0 || !File.Exists(path))
        {
            throw new IOException($"Creating the shortcut failed: {error.Trim()}");
        }
    }
}

/// <summary>Where shortcuts go.</summary>
public sealed record ShortcutDirectories(string Menu, string Desktop)
{
    public static ShortcutDirectories ForCurrentUser()
    {
        if (OperatingSystem.IsWindows())
        {
            return new ShortcutDirectories(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Vintner"),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg && Path.IsPathRooted(xdg)
            ? xdg
            : Path.Combine(home, ".local", "share");
        return new ShortcutDirectories(Path.Combine(dataHome, "applications"), XdgDesktop(home));
    }

    /// <summary>The desktop folder from <c>user-dirs.dirs</c> (localized names such as <c>桌面</c>), or <c>~/Desktop</c>.</summary>
    internal static string XdgDesktop(string home, string? userDirs = null)
    {
        var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } c && Path.IsPathRooted(c) ? c : Path.Combine(home, ".config");
        try
        {
            userDirs ??= File.Exists(Path.Combine(configHome, "user-dirs.dirs")) ? File.ReadAllText(Path.Combine(configHome, "user-dirs.dirs")) : null;
        }
        catch (IOException)
        {
            userDirs = null;
        }

        foreach (var line in (userDirs ?? string.Empty).Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("XDG_DESKTOP_DIR=", StringComparison.Ordinal))
            {
                var value = trimmed["XDG_DESKTOP_DIR=".Length..].Trim('"');
                return value.Replace("$HOME", home, StringComparison.Ordinal);
            }
        }

        return Path.Combine(home, "Desktop");
    }
}
