using System.Text.RegularExpressions;

namespace Vintner.Core.Detection;

public enum CandidateRole
{
    Main,

    /// <summary>A settings/configuration tool; offered as a secondary launch profile.</summary>
    Configuration,

    /// <summary>Installer, uninstaller, redistributable, crash handler…</summary>
    Excluded,
}

public sealed record ExecutableCandidate(string Path, ExecutableInfo Info, double Score, CandidateRole Role, string? Reason = null);

/// <summary>
/// Ranks executables inside a game directory (docs/modules/01-library.md §2.3).
/// </summary>
public static partial class MainExecutableFinder
{
    public const int MaxDepth = 3;
    public const int MaxFiles = 5000;

    public static IReadOnlyList<ExecutableCandidate> Find(string directory, bool isWindowsHost)
    {
        var root = new DirectoryInfo(directory);
        if (!root.Exists)
        {
            return [];
        }

        var files = Enumerate(root).ToList();
        var engine = DetectEngine(root, files, isWindowsHost);
        var rootName = root.Name;
        var named = NamedToStart(root);

        var candidates = new List<ExecutableCandidate>();
        foreach (var file in files)
        {
            if (!LooksExecutable(file, isWindowsHost))
            {
                continue;
            }

            var info = ExecutableInspector.Inspect(file.FullName);
            if (!IsRunnable(info, isWindowsHost))
            {
                continue;
            }

            var candidate = Score(file, info, root, rootName, engine, isWindowsHost);
            if (candidate.Role != CandidateRole.Excluded && named.Contains(file.Name))
            {
                candidate = candidate with { Score = candidate.Score + NamedToStartBonus, Reason = "named-to-start" };
            }

            candidates.Add(candidate);
        }

        PreferTranslations(candidates);
        return candidates
            .OrderBy(c => c.Role)
            .ThenByDescending(c => c.Score)
            .ThenBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// A translation patch often adds its own program next to the original (<c>BGI_CHS.exe</c> beside
    /// <c>BGI.exe</c>). Whoever installed it wants to play that one.
    /// </summary>
    private static void PreferTranslations(List<ExecutableCandidate> candidates)
    {
        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            if (candidate.Role != CandidateRole.Main || TranslationSuffix().Match(System.IO.Path.GetFileNameWithoutExtension(candidate.Path)) is not { Success: true } match)
            {
                continue;
            }

            var directory = System.IO.Path.GetDirectoryName(candidate.Path);
            var original = candidates.FirstOrDefault(c =>
                c.Role == CandidateRole.Main
                && string.Equals(System.IO.Path.GetDirectoryName(c.Path), directory, StringComparison.Ordinal)
                && string.Equals(System.IO.Path.GetFileNameWithoutExtension(c.Path), match.Groups["base"].Value, StringComparison.OrdinalIgnoreCase));
            if (original is not null)
            {
                candidates[i] = candidate with
                {
                    Score = Math.Max(candidate.Score, original.Score) + TranslationLead,
                    Reason = candidate.Reason ?? "translation",
                };
            }
        }
    }

    /// <summary>The best main executable, or null when the directory has none.</summary>
    public static ExecutableCandidate? FindMain(string directory, bool isWindowsHost) =>
        Find(directory, isWindowsHost).FirstOrDefault(c => c.Role == CandidateRole.Main);

    private static IEnumerable<FileInfo> Enumerate(DirectoryInfo root)
    {
        var count = 0;
        var queue = new Queue<(DirectoryInfo Dir, int Depth)>();
        queue.Enqueue((root, 0));
        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();
            FileSystemInfo[] entries;
            try
            {
                entries = dir.GetFileSystemInfos();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var entry in entries)
            {
                if (entry is FileInfo file)
                {
                    if (++count > MaxFiles)
                    {
                        yield break;
                    }

                    yield return file;
                }
                else if (entry is DirectoryInfo sub && depth < MaxDepth && !sub.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    queue.Enqueue((sub, depth + 1));
                }
            }
        }
    }

    private static bool LooksExecutable(FileInfo file, bool isWindowsHost)
    {
        var ext = file.Extension.ToLowerInvariant();
        if (ext is ".exe")
        {
            return true;
        }

        if (isWindowsHost)
        {
            return false;
        }

        // Linux native candidates: scripts, AppImages, extension-less or .x86_64 binaries.
        return ext is ".sh" or ".appimage" or ".x86_64" or ".x86" or ".bin" or ""
               && file.Length > 0
               && (ext.Length > 0 || (!OperatingSystem.IsWindows() && (file.UnixFileMode & UnixFileMode.UserExecute) != 0));
    }

    private static bool IsRunnable(ExecutableInfo info, bool isWindowsHost) =>
        info.Kind == ExecutableKind.WindowsPe || (!isWindowsHost && info.IsLinuxNative);

    private static ExecutableCandidate Score(
        FileInfo file, ExecutableInfo info, DirectoryInfo root, string rootName, EngineHint? engine, bool isWindowsHost)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(file.Name);
        var relative = System.IO.Path.GetRelativePath(root.FullName, file.FullName);
        var depth = relative.Count(c => c is '/' or '\\');

        if (ExcludedName().IsMatch(name))
        {
            return new ExecutableCandidate(file.FullName, info, -100, CandidateRole.Excluded, "excluded-name");
        }

        var role = ConfigurationName().IsMatch(name) ? CandidateRole.Configuration : CandidateRole.Main;
        double score = 0;

        if (engine is not null && string.Equals(engine.MainExecutable, file.FullName, StringComparison.Ordinal))
        {
            score += 100;
        }

        score += 40 * Similarity(name, rootName);
        score += depth switch
        {
            0 => 20,
            1 => 10,
            _ => 0,
        };

        var parent = file.Directory?.Name ?? string.Empty;
        if (depth > 0 && GameTitleGuesser.IsGeneric(parent))
        {
            score += 8;
        }

        score += Math.Min(15, Math.Log2(Math.Max(1, file.Length / 1024d)) * 1.2);

        if (info.Subsystem == PeSubsystem.Gui)
        {
            score += 10;
        }
        else if (info.Subsystem == PeSubsystem.Console)
        {
            score -= 20;
        }

        if (!isWindowsHost && info.IsLinuxNative)
        {
            // A native build beats running the Windows build through a runner.
            score += 30;
        }

        if (relative.Split('/', '\\').SkipLast(1).Any(d => AsideDirectory().IsMatch(d)))
        {
            // Copies kept for reference: the installed one is further up.
            score -= 40;
        }

        if (name.Contains("launcher", StringComparison.OrdinalIgnoreCase))
        {
            score -= 5;
        }

        return new ExecutableCandidate(file.FullName, info, Math.Round(score, 2), role);
    }

    /// <summary>Token overlap between two names after cleaning (0..1).</summary>
    internal static double Similarity(string a, string b)
    {
        var ta = Tokens(a);
        var tb = Tokens(b);
        if (ta.Count == 0 || tb.Count == 0)
        {
            return 0;
        }

        var joinedA = string.Concat(ta);
        var joinedB = string.Concat(tb);
        if (joinedA == joinedB)
        {
            return 1;
        }

        if (joinedA.Length >= 3 && joinedB.Length >= 3 && (joinedA.Contains(joinedB, StringComparison.Ordinal) || joinedB.Contains(joinedA, StringComparison.Ordinal)))
        {
            return 0.8;
        }

        var common = ta.Intersect(tb).Count();
        return (double)common / Math.Max(ta.Count, tb.Count);
    }

    private static List<string> Tokens(string s) =>
        GameTitleGuesser.Clean(s).ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

    private sealed record EngineHint(string Engine, string MainExecutable);

    private static EngineHint? DetectEngine(DirectoryInfo root, List<FileInfo> files, bool isWindowsHost)
    {
        var rootFiles = files.Where(f => string.Equals(f.DirectoryName, root.FullName, StringComparison.Ordinal)).ToList();
        var rootDirs = SafeDirectories(root);

        // Unity: Foo.exe next to Foo_Data/
        foreach (var exe in rootFiles.Where(f => f.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                                                 || (!isWindowsHost && f.Extension is ".x86_64" or ".x86")))
        {
            var stem = System.IO.Path.GetFileNameWithoutExtension(exe.Name);
            if (rootDirs.Contains(stem + "_Data"))
            {
                return new EngineHint("Unity", exe.FullName);
            }
        }

        // Ren'Py: renpy/ plus Foo.exe / Foo.sh
        if (rootDirs.Contains("renpy"))
        {
            var preferred = rootFiles.FirstOrDefault(f => !isWindowsHost && f.Extension == ".sh")
                            ?? rootFiles.FirstOrDefault(f => f.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                                                             && !f.Name.Contains("-32", StringComparison.Ordinal));
            if (preferred is not null)
            {
                return new EngineHint("RenPy", preferred.FullName);
            }
        }

        // Unreal: Engine/ plus a root launcher Foo.exe
        if (rootDirs.Contains("Engine"))
        {
            var launcher = rootFiles.FirstOrDefault(f => f.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                                                         && rootDirs.Contains(System.IO.Path.GetFileNameWithoutExtension(f.Name)));
            if (launcher is not null)
            {
                return new EngineHint("Unreal", launcher.FullName);
            }
        }

        // RPG Maker: Game.exe plus www/ (MV/MZ) or Data/ / *.rgss?a (XP/VX/Ace)
        var gameExe = rootFiles.FirstOrDefault(f => f.Name.Equals("Game.exe", StringComparison.OrdinalIgnoreCase));
        if (gameExe is not null && (rootDirs.Contains("www") || rootDirs.Contains("Data")
                                    || rootFiles.Any(f => f.Extension.StartsWith(".rgss", StringComparison.OrdinalIgnoreCase))))
        {
            return new EngineHint("RpgMaker", gameExe.FullName);
        }

        // KiriKiri: *.xp3 archives next to the executable; pick the largest root exe.
        if (rootFiles.Any(f => f.Extension.Equals(".xp3", StringComparison.OrdinalIgnoreCase)))
        {
            var exe = rootFiles
                .Where(f => f.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) && !ExcludedName().IsMatch(f.Name))
                .MaxBy(f => f.Length);
            if (exe is not null)
            {
                return new EngineHint("KiriKiri", exe.FullName);
            }
        }

        return null;
    }

    /// <summary>Lead of a translated program over the original beside it.</summary>
    internal const double TranslationLead = 40;

    /// <summary>Lead given to an executable a note in the folder names to start.</summary>
    internal const double NamedToStartBonus = 60;

    /// <summary>
    /// Executables a note next to them names to start: releases put the answer in a file name,
    /// such as "BGI_patch.exe 启动游戏 汉化移植v1.01版本.txt" (an empty file, only its name counts).
    /// </summary>
    private static HashSet<string> NamedToStart(DirectoryInfo root)
    {
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var note in root.EnumerateFiles().Where(f => !f.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)))
            {
                if (StartNote().Match(note.Name) is { Success: true } match)
                {
                    named.Add(match.Groups["exe"].Value);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No notes then.
        }

        return named;
    }

    private static HashSet<string> SafeDirectories(DirectoryInfo root)
    {
        try
        {
            return root.GetDirectories().Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    [GeneratedRegex(@"(?ix)^(
        unins.*|uninstall.*|setup.*|install.*|.*installer.*|.*redist.*|vc_?redist.*|vcredist.*|dxsetup|dxwebsetup|
        dotnet.*|ndp\d+.*|directx.*|.*crash.*|unitycrashhandler.*|crashpad.*|.*errorreport.*|bugreport.*|
        .*updater.*|update|patch(er)?|notification_helper|cefsharp.*|qtwebengineprocess|.*helper|
        python\w*|pythonw|java|javaw|ue4prereqsetup.*|ueprereqsetup.*|easyanticheat.*|be(service|launcher)?_?.*setup.*|
        zsync.*|7z.*|unrar|rar|winrar|
        .*\.vintner|
        # patch installers, and the support tools BGI games come with
        patch_?(setup|install).*|.*(补丁|補丁|パッチ).*|bhvc|(is)?esu(for\w+)?|pcinformationviewer
    )$")]
    private static partial Regex ExcludedName();

    /// <summary>Folders with patches and backups of the original files.</summary>
    [GeneratedRegex(@"(?i)(备份|備份|补丁|補丁|パッチ|バックアップ|backup|^patch(es)?$|^bak$)")]
    private static partial Regex AsideDirectory();

    [GeneratedRegex(@"^(?<base>.+?)(?:[-_ .]?(?:CHS|Chs|chs|CHT|Cht|cht|汉化版?|漢化版?|中文版?)|[-_ .](?i:cn|sc|tc|zh|en|eng|english))$")]
    private static partial Regex TranslationSuffix();

    // A word for starting (启动, 运行, 開始, 起動, start, run, launch, play) and "<name>.exe", either order.
    [GeneratedRegex(@"(?i)^(?=.*(?:启动|啟動|运行|運行|开始|開始|起動|start|run|launch|play))(?:.*?[\s【\[（(「])?(?<exe>[^\s\\/:*?""<>|【\[（(「]+\.exe)(?![a-z0-9])")]
    private static partial Regex StartNote();

    [GeneratedRegex(@"(?ix)^(.*config.*|.*setting.*|.*setup_?tool.*|.*設定.*|.*设定.*|.*设置.*|settei|.*options?)$")]
    private static partial Regex ConfigurationName();
}
