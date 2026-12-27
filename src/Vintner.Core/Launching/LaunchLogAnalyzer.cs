using System.Globalization;
using System.Text.RegularExpressions;
using Vintner.Core.Localization;

namespace Vintner.Core.Launching;

public enum LaunchFindingKind
{
    /// <summary>Wine could not load a DLL the game imports.</summary>
    MissingDll,

    /// <summary>An unhandled exception inside Wine (with winedbg's backtrace when available).</summary>
    WineCrash,

    /// <summary>A Python traceback: the Proton script, protonfixes or a Ren'Py game.</summary>
    PythonError,

    /// <summary>An unhandled .NET exception (Wine Mono or a native .NET game).</summary>
    DotNetException,

    /// <summary>The process was killed by a signal (segmentation fault, abort…).</summary>
    Signal,

    /// <summary>DXVK/VKD3D found no Vulkan device.</summary>
    VulkanUnavailable,

    /// <summary>Errors from Wine's media stack (opening/ending movies of visual novels).</summary>
    VideoPlayback,

    /// <summary>A log or crash file the game wrote itself.</summary>
    GameLogFile,

    /// <summary>A non-zero exit soon after the start without a recognised cause.</summary>
    EarlyExit,

    /// <summary>The locale the game runs in is not installed: text turns into mojibake.</summary>
    LocaleMissing,

    /// <summary>A message box the game showed: many games explain there why they cannot start.</summary>
    GameMessage,

    /// <summary>The game closed by itself right after the start and reported success.</summary>
    QuickExit,

    /// <summary>A DLL was looked up by a full path whose characters Wine cannot read (<see cref="PathAlias"/>).</summary>
    PathCharacters,
}

/// <param name="Evidence">The log lines the finding is based on (a backtrace or traceback for crashes).</param>
public sealed record LaunchFinding(LaunchFindingKind Kind, LocalizableText Message, string Summary, string? Evidence = null)
{
    /// <summary>The game ended because of this (as opposed to a hint).</summary>
    public bool IsCrash => Kind is LaunchFindingKind.WineCrash or LaunchFindingKind.PythonError or LaunchFindingKind.DotNetException
        or LaunchFindingKind.Signal or LaunchFindingKind.EarlyExit;

    /// <summary>The winetricks verb that provides the missing DLL.</summary>
    public string? Verb { get; init; }

    /// <summary>The file the finding points to (<see cref="LaunchFindingKind.GameLogFile"/>).</summary>
    public string? File { get; init; }

    /// <summary>The game ended shortly after this: it is likely the reason, not something shown while playing.</summary>
    public bool ExplainsExit { get; init; }

    /// <summary>Worth telling the user about when the game ends.</summary>
    public bool IsProblem => IsCrash || ExplainsExit
        || Kind is LaunchFindingKind.PathCharacters or LaunchFindingKind.MissingDll or LaunchFindingKind.VulkanUnavailable or LaunchFindingKind.LocaleMissing;
}

/// <summary>
/// Reads a launch log and explains what went wrong:
/// missing DLLs with the winetricks verb that provides them, crashes with their call stacks,
/// Python and .NET errors, signals, missing Vulkan and video playback errors.
/// </summary>
public static partial class LaunchLogAnalyzer
{
    public const string DiagnosisHeader = "=== Diagnosis ===";
    public const string GameFilesHeader = "=== Files the game wrote during this session ===";
    public const string GameFileTail = "--- end of ";

    /// <summary>Written to the log when the user stops the game from Vintner.</summary>
    public const string StopRequested = "[vintner] stop requested by user";

    private const int MaxEvidenceLines = 60;
    private const int MaxMessages = 5;

    /// <summary>A game that ends sooner than this has most likely failed to start.</summary>
    private static readonly TimeSpan EarlyEnd = TimeSpan.FromSeconds(30);

    /// <summary>Winetricks verbs for DLLs games commonly need (lower-case file name prefix → verb).</summary>
    private static readonly (string Prefix, string Verb)[] Verbs =
    [
        ("d3dx9_", "d3dx9"),
        ("d3dx10_", "d3dx10_43"),
        ("d3dx11_", "d3dx11_43"),
        ("d3dcompiler_43", "d3dcompiler_43"),
        ("d3dcompiler_47", "d3dcompiler_47"),
        ("xinput1_", "xinput"),
        ("xaudio2_", "xact"),
        ("x3daudio1_", "xact"),
        ("xactengine", "xact"),
        ("msvcp140", "vcrun2022"),
        ("vcruntime140", "vcrun2022"),
        ("msvcp120", "vcrun2013"),
        ("msvcr120", "vcrun2013"),
        ("msvcp110", "vcrun2012"),
        ("msvcr110", "vcrun2012"),
        ("msvcp100", "vcrun2010"),
        ("msvcr100", "vcrun2010"),
        ("msvcp90", "vcrun2008"),
        ("msvcr90", "vcrun2008"),
        ("msvcp80", "vcrun2005"),
        ("msvcr80", "vcrun2005"),
        ("msvcp71", "vcrun2003"),
        ("msvcr71", "vcrun2003"),
        ("mfc42", "mfc42"),
        ("mfc140", "vcrun2022"),
        ("msvbvm60", "vb6run"),
        ("quartz", "quartz"),
        ("devenum", "devenum"),
        ("wmvcore", "wmp11"),
        ("wmasf", "wmp11"),
        ("qasf", "wmp11"),
        ("l3codecx", "l3codecx"),
        ("dsound", "dsound"),
        ("d3d8", "d3dx9"),
        ("dinput8", "dinput8"),
        ("physxloader", "physx"),
        ("physxcore", "physx"),
        ("msxml3", "msxml3"),
        ("msxml6", "msxml6"),
        ("gdiplus", "gdiplus"),
        ("riched20", "riched20"),
        ("mscoree", "dotnet48"),
    ];

    /// <summary>Wine exception codes worth naming (as printed: lower-case, 8 digits).</summary>
    private static readonly Dictionary<string, string> ExceptionCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["c0000005"] = "access violation",
        ["c0000094"] = "integer division by zero",
        ["c00000fd"] = "stack overflow",
        ["c0000409"] = "stack buffer overrun (security check)",
        ["c000001d"] = "illegal instruction",
        ["c0000135"] = "DLL not found",
        ["c0000139"] = "entry point not found",
        ["80000003"] = "breakpoint",
        ["e06d7363"] = "unhandled C++ exception",
        ["0eedfade"] = "unhandled Delphi exception",
        ["e0434352"] = "unhandled .NET exception",
    };

    /// <param name="exitCode">Read from the log's "Ended" line when not given.</param>
    public static IReadOnlyList<LaunchFinding> Analyze(string log, int? exitCode = null, TimeSpan? ranFor = null)
    {
        ArgumentNullException.ThrowIfNull(log);
        // Vintner's own notes go to the same file while the game writes, so one can end up in the
        // middle of an error and be taken for a part of it.
        var lines = log.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')
            .Where(l => l == StopRequested || !l.StartsWith("[vintner] ", StringComparison.Ordinal))
            .ToArray();
        var findings = new List<LaunchFinding>();
        var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var video = new List<string>();
        var messages = new List<(string Text, string Line)>();
        var seenCrash = false;
        var stopped = false;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line == DiagnosisHeader)
            {
                // Written by an earlier analysis of the same file.
                break;
            }

            if (line == StopRequested)
            {
                stopped = true;
                continue;
            }

            if (Ended().Match(line) is { Success: true } ended)
            {
                exitCode ??= int.TryParse(ended.Groups["code"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
                ranFor ??= TimeSpan.TryParse(ended.Groups["ran"].Value, CultureInfo.InvariantCulture, out var ran) ? ran : null;
                continue;
            }

            if (MessageBox().Match(line) is { Success: true } box)
            {
                if (DecodeWineString(box.Groups["text"].Value) is { } text && messages.All(m => m.Text != text))
                {
                    messages.Add((text, line.Trim()));
                }

                continue;
            }

            if (LocaleMissing().Match(line) is { Success: true } locale)
            {
                findings.Add(new LaunchFinding(
                    LaunchFindingKind.LocaleMissing,
                    LocalizableText.Of("Launch.Warning.LocaleMissing", ("locale", locale.Groups[1].Value)),
                    $"locale {locale.Groups[1].Value} is not installed",
                    line.Trim()));
                continue;
            }

            if (MissingDll().Match(line) is { Success: true } dll)
            {
                var name = dll.Groups["dll"].Value;
                if (missing.Add(name))
                {
                    // Wine quotes and escapes the path: L"Z:\\games\\vn\\game.exe".
                    var by = dll.Groups["by"].Value.Trim();
                    if (by.StartsWith("L\"", StringComparison.Ordinal) && by.EndsWith('"'))
                    {
                        by = DecodeWineString(by[2..^1]) ?? by;
                    }

                    // A patch's loader wrote the DLL's full path in the Windows code page: Wine reads
                    // only ASCII there, the DLL itself is where it should be.
                    if (name.Contains('\\', StringComparison.Ordinal) && PathAlias.IsNeeded(name))
                    {
                        var file = name[(name.LastIndexOf('\\') + 1)..];
                        findings.Add(new LaunchFinding(
                            LaunchFindingKind.PathCharacters,
                            LocalizableText.Of("Launch.Finding.PathCharacters", ("dll", file)),
                            $"{file} cannot be loaded because the game's path is not ASCII (needed by {by})",
                            line.Trim()));
                        continue;
                    }

                    var verb = VerbFor(name);
                    findings.Add(new LaunchFinding(
                        LaunchFindingKind.MissingDll,
                        verb is null
                            ? LocalizableText.Of("Launch.Finding.MissingDll", ("dll", name), ("by", by))
                            : LocalizableText.Of("Launch.Finding.MissingDll.Verb", ("dll", name), ("by", by), ("verb", verb)),
                        $"{name} is missing (needed by {by}){(verb is null ? string.Empty : $"; winetricks verb: {verb}")}",
                        line.Trim())
                    {
                        Verb = verb,
                    });
                }

                continue;
            }

            // A game the user stops is killed; what it prints then is no crash.
            if (!seenCrash && !stopped && WineCrash(line) is { } what)
            {
                seenCrash = true;
                var evidence = CollectWineCrash(lines, i);
                findings.Add(new LaunchFinding(
                    LaunchFindingKind.WineCrash,
                    LocalizableText.Of(evidence.Contains("Backtrace:", StringComparison.Ordinal) ? "Launch.Finding.WineCrash.Backtrace" : "Launch.Finding.WineCrash", ("what", what)),
                    $"crash in Wine: {what}",
                    evidence));
                continue;
            }

            // Python, and Ren'Py's traceback.txt ("Full traceback:").
            if (line.StartsWith("Traceback (most recent call last):", StringComparison.Ordinal) || line == "Full traceback:")
            {
                var (evidence, error) = CollectTraceback(lines, i);
                findings.Add(new LaunchFinding(
                    LaunchFindingKind.PythonError,
                    LocalizableText.Of("Launch.Finding.Python", ("error", error)),
                    $"Python error: {error}",
                    evidence));
                continue;
            }

            if (DotNetUnhandled().Match(line) is { Success: true } dotnet)
            {
                var (evidence, _) = CollectIndented(lines, i, l => l.StartsWith("   at ", StringComparison.Ordinal) || l.StartsWith(" ---> ", StringComparison.Ordinal) || l.StartsWith("   --- ", StringComparison.Ordinal));
                var error = dotnet.Groups[1].Value.Trim();
                findings.Add(new LaunchFinding(
                    LaunchFindingKind.DotNetException,
                    LocalizableText.Of("Launch.Finding.DotNet", ("error", error)),
                    $".NET exception: {error}",
                    evidence));
                continue;
            }

            if (Vulkan().IsMatch(line) && findings.All(f => f.Kind != LaunchFindingKind.VulkanUnavailable))
            {
                findings.Add(new LaunchFinding(
                    LaunchFindingKind.VulkanUnavailable,
                    LocalizableText.Of("Launch.Finding.Vulkan"),
                    "no usable Vulkan device for DXVK/VKD3D",
                    line.Trim()));
                continue;
            }

            if (Media().IsMatch(line) && video.Count < 20)
            {
                video.Add(line.Trim());
            }
        }

        if (video.Count > 0)
        {
            var module = Media().Match(video[0]).Groups[1].Value;
            findings.Add(new LaunchFinding(
                LaunchFindingKind.VideoPlayback,
                LocalizableText.Of("Launch.Finding.Video", ("module", module)),
                $"video playback errors ({module})",
                string.Join('\n', video)));
        }

        foreach (var file in GameFiles(lines))
        {
            findings.Add(new LaunchFinding(
                LaunchFindingKind.GameLogFile,
                LocalizableText.Of("Launch.Finding.GameFile", ("path", file)),
                $"the game wrote {file}")
            {
                File = file,
            });
        }

        // The latest messages count: the last one is what the game ended with.
        var endedEarly = !stopped && ranFor < TimeSpan.FromSeconds(60);
        foreach (var (text, line) in messages.TakeLast(MaxMessages))
        {
            findings.Add(new LaunchFinding(
                LaunchFindingKind.GameMessage,
                LocalizableText.Of("Launch.Finding.Message", ("text", text)),
                $"the game showed a message: {text.ReplaceLineEndings(" ")}",
                line)
            {
                // "Do you want to quit?" is a question, not a reason.
                ExplainsExit = endedEarly && !IsQuestion(text),
            });
        }

        if (stopped)
        {
            return findings;
        }

        if (exitCode is > 128 and <= 128 + 31)
        {
            var signal = exitCode.Value - 128;
            findings.Insert(0, new LaunchFinding(
                LaunchFindingKind.Signal,
                LocalizableText.Of("Launch.Finding.Signal", ("signal", signal), ("name", SignalName(signal))),
                $"killed by signal {signal} ({SignalName(signal)})"));
        }
        else if (exitCode is { } code && ranFor is { } duration && duration < EarlyEnd
                 && !findings.Any(f => f.IsCrash || f.ExplainsExit || f.Kind == LaunchFindingKind.PathCharacters || (code == 0 && f.IsProblem)))
        {
            var seconds = Math.Max(1, (int)Math.Round(duration.TotalSeconds));
            findings.Add(code == 0
                ? new LaunchFinding(
                    LaunchFindingKind.QuickExit,
                    LocalizableText.Of("Launch.Finding.QuickExit", ("seconds", seconds)),
                    string.Create(CultureInfo.InvariantCulture, $"closed after {seconds}s without reporting an error"))
                : new LaunchFinding(
                LaunchFindingKind.EarlyExit,
                LocalizableText.Of("Launch.Finding.EarlyExit", ("code", code), ("seconds", seconds)),
                string.Create(CultureInfo.InvariantCulture, $"exited with code {code} after {seconds}s without a recognised cause")));
        }

        return findings;
    }

    /// <summary>The diagnosis section appended to the launch log (English, like the rest of the file).</summary>
    public static string Format(IReadOnlyList<LaunchFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        var builder = new System.Text.StringBuilder();
        builder.Append(DiagnosisHeader).Append('\n');
        if (findings.Count == 0)
        {
            builder.Append("No known problem found.\n");
        }

        foreach (var finding in findings)
        {
            builder.Append("- ").Append(finding.Summary).Append('\n');
        }

        return builder.ToString();
    }

    public static string? VerbFor(string dll)
    {
        var name = dll.ToLowerInvariant();
        return Verbs.FirstOrDefault(v => name.StartsWith(v.Prefix, StringComparison.Ordinal)).Verb;
    }

    public static string SignalName(int signal) => signal switch
    {
        1 => "SIGHUP",
        2 => "SIGINT, interrupted",
        4 => "SIGILL, illegal instruction",
        6 => "SIGABRT, aborted",
        7 => "SIGBUS, bus error",
        8 => "SIGFPE, arithmetic error",
        9 => "SIGKILL, killed",
        11 => "SIGSEGV, segmentation fault",
        13 => "SIGPIPE",
        15 => "SIGTERM, terminated",
        _ => "signal " + signal.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>
    /// The text of Wine's <c>L"…"</c> notation, where everything outside ASCII is <c>\</c> and four hex
    /// digits; null when it is not text (some programs pass garbage) or empty.
    /// </summary>
    internal static string? DecodeWineString(string escaped)
    {
        var text = new System.Text.StringBuilder(escaped.Length);
        for (var i = 0; i < escaped.Length; i++)
        {
            if (escaped[i] != '\\' || i + 1 >= escaped.Length)
            {
                text.Append(escaped[i]);
                continue;
            }

            if (i + 4 < escaped.Length && ushort.TryParse(escaped.AsSpan(i + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var unit))
            {
                if (unit < 0x20 && unit is not (0x09 or 0x0A or 0x0D))
                {
                    return null;
                }

                text.Append((char)unit);
                i += 4;
                continue;
            }

            i++;
            text.Append(escaped[i] switch
            {
                'n' => "\n",
                'r' => string.Empty,
                't' => "\t",
                var other => other.ToString(),
            });
        }

        var result = text.ToString().Trim();
        return result.Length == 0 ? null : result;
    }

    private static bool IsQuestion(string text) => text.TrimEnd(' ', '\n', '。', '.', ')', '）') is { Length: > 0 } t && (t[^1] is '?' or '？' or '吗' or '嗎' || t.EndsWith("ますか", StringComparison.Ordinal));

    private static string? WineCrash(string line)
    {
        if (PageFault().Match(line) is { Success: true } fault)
        {
            return $"page fault on {fault.Groups[1].Value} access to {fault.Groups[2].Value} at address {fault.Groups[3].Value}";
        }

        if (WineException().Match(line) is { Success: true } exception)
        {
            var code = exception.Groups[1].Value.ToLowerInvariant().PadLeft(8, '0');
            return ExceptionCodes.TryGetValue(code, out var name) ? $"exception 0x{code} ({name})" : $"exception 0x{code}";
        }

        return WinedbgUnhandled().Match(line) is { Success: true } winedbg ? winedbg.Groups[1].Value.Trim() : null;
    }

    /// <summary>The crash line and what follows: register dump, backtrace and module list (trimmed).</summary>
    private static string CollectWineCrash(string[] lines, int start)
    {
        var taken = new List<string>();
        for (var i = start; i < lines.Length && taken.Count < MaxEvidenceLines; i++)
        {
            var line = lines[i];
            if (i > start && (line.StartsWith("Modules:", StringComparison.Ordinal) || line.StartsWith("Threads:", StringComparison.Ordinal)
                              || line.StartsWith("=== ", StringComparison.Ordinal)))
            {
                break;
            }

            taken.Add(line);
        }

        return string.Join('\n', taken).TrimEnd();
    }

    private static (string Evidence, string Error) CollectTraceback(string[] lines, int start)
    {
        var taken = new List<string> { lines[start] };
        var error = string.Empty;
        for (var i = start + 1; i < lines.Length && taken.Count < MaxEvidenceLines; i++)
        {
            var line = lines[i];
            taken.Add(line);
            if (line.Length > 0 && !char.IsWhiteSpace(line[0]))
            {
                error = line.Trim();
                break;
            }
        }

        return (string.Join('\n', taken), error);
    }

    private static (string Evidence, int End) CollectIndented(string[] lines, int start, Func<string, bool> continues)
    {
        var taken = new List<string> { lines[start] };
        var i = start + 1;
        for (; i < lines.Length && taken.Count < MaxEvidenceLines && continues(lines[i]); i++)
        {
            taken.Add(lines[i]);
        }

        return (string.Join('\n', taken), i);
    }

    /// <summary>Paths listed under <see cref="GameFilesHeader"/>.</summary>
    private static IEnumerable<string> GameFiles(string[] lines)
    {
        var inSection = false;
        foreach (var line in lines)
        {
            if (line == GameFilesHeader)
            {
                inSection = true;
                continue;
            }

            if (inSection)
            {
                if (!line.StartsWith("  ", StringComparison.Ordinal))
                {
                    yield break;
                }

                var path = line.Trim();
                var size = path.LastIndexOf(" (", StringComparison.Ordinal);
                yield return size > 0 ? path[..size] : path;
            }
        }
    }

    [GeneratedRegex(@"^=== Ended: reason=\w+, exit code=(?<code>-?\d+|unknown).*?, ran for (?<ran>[\d.:]+)")]
    private static partial Regex Ended();

    // Wine marks a string it cut off with "..." after the closing quote.
    [GeneratedRegex(@"trace:msgbox:MSGBOX_OnInit L""(?<text>.*)""(?:\.\.\.)?\s*$")]
    private static partial Regex MessageBox();

    [GeneratedRegex(@"^Warning:\s+locale (\S+) is not installed on this system")]
    private static partial Regex LocaleMissing();

    [GeneratedRegex(@"err:module:import_dll (?:Library|Loading library) (?<dll>[A-Z]:\\.+?|[^\s()]+?)(?<=\.(?:dll|drv|ocx|ax|exe)) \(which is needed by (?<by>.+?)\) not found", RegexOptions.IgnoreCase)]
    private static partial Regex MissingDll();

    [GeneratedRegex(@"Unhandled page fault on (\w+) access to (0x[0-9A-Fa-f]+|[0-9A-Fa-f]+) at address (0x[0-9A-Fa-f]+|[0-9A-Fa-f]+)")]
    private static partial Regex PageFault();

    [GeneratedRegex(@"(?:wine: Unhandled exception 0x|err:seh:\w+ Unhandled exception code |^Unhandled exception: 0x)([0-9A-Fa-f]{1,8})\b")]
    private static partial Regex WineException();

    [GeneratedRegex(@"^Unhandled exception: (.+?)(?: in (?:32|64)-bit code.*)?$")]
    private static partial Regex WinedbgUnhandled();

    [GeneratedRegex(@"^Unhandled [Ee]xception\.?\s+(System\.[\w.]+(?:Exception|Error)\b.*)$")]
    private static partial Regex DotNetUnhandled();

    [GeneratedRegex(@"vkCreateInstance failed|Failed to create Vulkan instance|DXVK: No adapters found|No Vulkan adapters found|vkEnumeratePhysicalDevices failed|err:vulkan:.*(?:Failed to load|not found)", RegexOptions.IgnoreCase)]
    private static partial Regex Vulkan();

    [GeneratedRegex(@"err:(mfplat|quartz|winegstreamer|gstreamer|dshow|strmbase|wmvcore|mf|amstream):")]
    private static partial Regex Media();
}
