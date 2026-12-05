using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Vintner.Core.Detection;

/// <summary>
/// Derives a readable title and the game's root directory from file names.
/// Metadata providers (M3) replace this with real titles later.
/// </summary>
public static partial class GameTitleGuesser
{
    /// <summary>Directory names that describe a build layout rather than the game.</summary>
    private static readonly HashSet<string> GenericDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "bin32", "bin64", "binaries", "win32", "win64", "x86", "x64", "x86_64", "amd64",
        "game", "games", "release", "shipping", "windows", "linux", "data", "app", "program", "exe",
    };

    /// <summary>Walks up from the executable's directory past generic build folders (at most 3 levels).</summary>
    public static string GuessInstallDirectory(string executablePath)
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(executablePath))!);
        for (var i = 0; i < 3 && directory.Parent is not null && IsGeneric(directory.Name); i++)
        {
            directory = directory.Parent;
        }

        return directory.FullName;
    }

    public static string Guess(string executablePath, string installDirectory)
    {
        var directoryName = Path.GetFileName(installDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var fromDirectory = Clean(directoryName);
        if (fromDirectory.Length > 0 && !IsGeneric(directoryName))
        {
            return fromDirectory;
        }

        var fromFile = Clean(Path.GetFileNameWithoutExtension(executablePath));
        return fromFile.Length > 0 ? fromFile : Path.GetFileName(executablePath);
    }

    public static bool IsGeneric(string directoryName) => GenericDirectoryNames.Contains(directoryName);

    /// <summary>Turns <c>My_Game-v1.02 (x64)</c> into <c>My Game</c>; keeps CJK text intact.</summary>
    public static string Clean(string name)
    {
        var s = name.Normalize(NormalizationForm.FormKC);
        s = Bracketed().Replace(s, " ");
        s = Version().Replace(s, " ");
        s = s.Replace('_', ' ').Replace('.', ' ');
        s = SplitCamelCase(s);
        s = Hyphens().Replace(s, " ");
        s = Whitespace().Replace(s, " ").Trim(' ', '-');
        return s;
    }

    private static string SplitCamelCase(string s)
    {
        // Only split pure ASCII identifiers such as "MyGameTitle"; leave mixed/CJK text alone.
        if (s.Contains(' ', StringComparison.Ordinal) || !s.All(char.IsAscii))
        {
            return s;
        }

        var builder = new StringBuilder(s.Length + 8);
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (i > 0 && char.IsUpper(c) && (char.IsLower(s[i - 1]) || (i + 1 < s.Length && char.IsLower(s[i + 1]) && char.IsUpper(s[i - 1]))))
            {
                builder.Append(' ');
            }

            builder.Append(c);
        }

        return builder.ToString().ToString(CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)|【[^】]*】|（[^）]*）")]
    private static partial Regex Bracketed();

    [GeneratedRegex(@"(?i)(?<![a-z])v(?:er(?:sion)?)?\.?\s?\d+(?:[.\-_]\d+)*[a-z]?\b")]
    private static partial Regex Version();

    [GeneratedRegex(@"\s-\s|(?<=\s)-|-(?=\s)")]
    private static partial Regex Hyphens();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
