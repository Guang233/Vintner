using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Vintner.Core.Tracking;

namespace Vintner.Platform.Linux.Processes;

/// <summary>Helpers for reading <c>/proc</c>.</summary>
[SupportedOSPlatform("linux")]
internal static partial class ProcFs
{
    public const int SigTerm = 15;
    public const int SigKill = 9;

    private static readonly Lazy<int> CurrentUid = new(() => ReadUid(Environment.ProcessId) ?? -1);

    public static int Uid => CurrentUid.Value;

    public static IEnumerable<int> AllPids()
    {
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
        {
            if (int.TryParse(Path.GetFileName(dir), NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
            {
                yield return pid;
            }
        }
    }

    /// <summary>Builds an entry for <paramref name="pid"/>, or null if it vanished or is a zombie.</summary>
    public static ProcessEntry? Describe(int pid)
    {
        try
        {
            if (IsZombie(pid))
            {
                return null;
            }

            var args = ReadCmdline(pid);
            string name;
            if (args.Length > 0 && args[0].Length > 0)
            {
                name = ProcessClassifier.NormalizeName(args[0]);
            }
            else
            {
                name = File.ReadAllText($"/proc/{pid}/comm").Trim();
            }

            return new ProcessEntry(pid, name, args.Length > 0 ? string.Join(' ', args) : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string[] ReadCmdline(int pid)
    {
        var bytes = File.ReadAllBytes($"/proc/{pid}/cmdline");
        if (bytes.Length == 0)
        {
            return [];
        }

        return Encoding.UTF8.GetString(bytes).TrimEnd('\0').Split('\0');
    }

    public static bool IsZombie(int pid)
    {
        // /proc/<pid>/stat: "pid (comm) S ..." – comm may contain spaces/parentheses.
        var stat = File.ReadAllText($"/proc/{pid}/stat");
        var close = stat.LastIndexOf(')');
        return close > 0 && close + 2 < stat.Length && stat[close + 2] is 'Z' or 'X';
    }

    public static int? ReadUid(int pid)
    {
        try
        {
            foreach (var line in File.ReadLines($"/proc/{pid}/status"))
            {
                if (line.StartsWith("Uid:", StringComparison.Ordinal))
                {
                    var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    return int.Parse(parts[1], CultureInfo.InvariantCulture);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            // Process vanished.
        }

        return null;
    }

    /// <summary>True when the process environment contains exactly <paramref name="assignment"/> (<c>NAME=value</c>).</summary>
    public static bool EnvironmentContains(int pid, string assignment)
    {
        try
        {
            var bytes = File.ReadAllBytes($"/proc/{pid}/environ");
            var needle = Encoding.UTF8.GetBytes(assignment);
            var span = bytes.AsSpan();
            while (span.Length > 0)
            {
                var end = span.IndexOf((byte)0);
                var entry = end < 0 ? span : span[..end];
                if (entry.SequenceEqual(needle))
                {
                    return true;
                }

                if (end < 0)
                {
                    break;
                }

                span = span[(end + 1)..];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not readable (other user / vanished).
        }

        return false;
    }

    /// <summary>The unified (v2) cgroup path of a process, e.g. <c>/user.slice/…/app.slice/x.scope</c>.</summary>
    public static string? ReadCgroup(int pid)
    {
        try
        {
            foreach (var line in File.ReadLines($"/proc/{pid}/cgroup"))
            {
                if (line.StartsWith("0::", StringComparison.Ordinal))
                {
                    return line[3..];
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Vanished.
        }

        return null;
    }

    /// <summary>Parent process id from <c>/proc/&lt;pid&gt;/stat</c>, or null if the process vanished.</summary>
    public static int? ReadParentPid(int pid)
    {
        try
        {
            var stat = File.ReadAllText($"/proc/{pid}/stat");
            var close = stat.LastIndexOf(')');
            var fields = stat[(close + 2)..].Split(' ');
            return fields.Length > 1 && int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ppid) ? ppid : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>The kernel's short process name (<c>/proc/&lt;pid&gt;/comm</c>, at most 15 characters).</summary>
    public static string? ReadComm(int pid)
    {
        try
        {
            return File.ReadAllText($"/proc/{pid}/comm").Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static bool Signal(int pid, int signal) => pid > 0 && Kill(pid, signal) == 0;

    [LibraryImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static partial int Kill(int pid, int signal);
}
