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

    /// <summary>An Enigma Virtual Box game on a Wine older than 11, which cannot read its packed files.</summary>
    PackedFilesNeedNewerRunner,
}

/// <param name="Evidence">The log lines the finding is based on (a backtrace or traceback for crashes).</param>
public sealed record LaunchFinding(LaunchFindingKind Kind, LocalizableText Message, string Summary, string? Evidence = null)
{
    /// <summary>The game ended because of this (as opposed to a hint).</summary>
    public bool IsCrash => Kind is LaunchFindingKind.WineCrash or LaunchFindingKind.PythonError or LaunchFindingKind.DotNetException
        or LaunchFindingKind.Signal or LaunchFindingKind.EarlyExit;
}

/// <summary>
/// Reads a launch log and explains what went wrong (docs/modules/05-launch-and-tracking.md §7):
/// missing DLLs with the winetricks verb that provides them, crashes with their call stacks,
/// Python and .NET errors, signals, missing Vulkan and video playback errors.
/// </summary>
public static partial class LaunchLogAnalyzer
{
    public const string DiagnosisHeader = "=== Diagnosis ===";
    public const string GameFilesHeader = "=== Files the game wrote during this session ===";
    public const string GameFileTail = "--- end of ";

    private const int MaxEvidenceLines = 60;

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

    public static IReadOnlyList<LaunchFinding> Analyze(string log, int? exitCode = null, TimeSpan? ranFor = null)
    {
        ArgumentNullException.ThrowIfNull(log);
        var lines = log.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var findings = new List<LaunchFinding>();
        var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var video = new List<string>();
        var seenCrash = false;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line == DiagnosisHeader)
            {
                // Written by an earlier analysis of the same file.
                break;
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

            if (PackedFilesNeedNewerRunner().Match(line) is { Success: true } packed)
            {
                findings.Add(new LaunchFinding(
                    LaunchFindingKind.PackedFilesNeedNewerRunner,
                    LocalizableText.Of(
                        "Launch.Warning.PackedFilesNeedNewerRunner",
                        ("path", packed.Groups["path"].Value),
                        ("runner", packed.Groups["runner"].Value),
                        ("version", packed.Groups["version"].Value)),
                    $"Enigma Virtual Box executable on {packed.Groups["runner"].Value}, which cannot read its packed files",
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
                        by = by[2..^1].Replace(@"\\", @"\", StringComparison.Ordinal);
                    }

                    var verb = VerbFor(name);
                    findings.Add(new LaunchFinding(
                        LaunchFindingKind.MissingDll,
                        verb is null
                            ? LocalizableText.Of("Launch.Finding.MissingDll", ("dll", name), ("by", by))
                            : LocalizableText.Of("Launch.Finding.MissingDll.Verb", ("dll", name), ("by", by), ("verb", verb)),
                        $"{name} is missing (needed by {by}){(verb is null ? string.Empty : $"; winetricks verb: {verb}")}",
                        line.Trim()));
                }

                continue;
            }

            if (!seenCrash && WineCrash(line) is { } what)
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
                $"the game wrote {file}"));
        }

        if (exitCode is > 128 and <= 128 + 31)
        {
            var signal = exitCode.Value - 128;
            findings.Insert(0, new LaunchFinding(
                LaunchFindingKind.Signal,
                LocalizableText.Of("Launch.Finding.Signal", ("signal", signal), ("name", SignalName(signal))),
                $"killed by signal {signal} ({SignalName(signal)})"));
        }
        else if (exitCode is { } code && code != 0 && ranFor is { } duration && duration < TimeSpan.FromSeconds(30)
                 && !findings.Any(f => f.IsCrash))
        {
            var seconds = Math.Max(1, (int)Math.Round(duration.TotalSeconds));
            findings.Add(new LaunchFinding(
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

    [GeneratedRegex(@"^Warning:\s+locale (\S+) is not installed on this system")]
    private static partial Regex LocaleMissing();

    [GeneratedRegex(@"^Warning:\s+Enigma Virtual Box executable (?<path>.+?) on (?<runner>\S+): Wine before (?<version>\d+)")]
    private static partial Regex PackedFilesNeedNewerRunner();

    [GeneratedRegex(@"err:module:import_dll (?:Library|Loading library) (?<dll>[^\s()]+?\.(?:dll|drv|ocx|ax|exe)) \(which is needed by (?<by>.+?)\) not found", RegexOptions.IgnoreCase)]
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
