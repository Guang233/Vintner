using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vintner.Core.Runners;

/// <summary>Graphics components installed into Wine prefixes (docs/modules/02-runners.md §8).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ComponentKind>))]
public enum ComponentKind
{
    /// <summary>Direct3D 8/9/10/11 on Vulkan.</summary>
    Dxvk,

    /// <summary>Direct3D 12 on Vulkan.</summary>
    Vkd3dProton,

    /// <summary>NVAPI for DXVK (DLSS, Reflex) on NVIDIA GPUs.</summary>
    DxvkNvapi,
}

/// <summary>A downloaded component release in <c>&lt;data&gt;/components/&lt;kind&gt;/&lt;name&gt;</c>.</summary>
public sealed record InstalledComponent(ComponentKind Kind, string Version, string Path)
{
    public string DisplayName => $"{ComponentLayout.Name(Kind)} {Version}";
}

/// <summary>A component copied into a prefix; recorded so it can be switched or removed.</summary>
public sealed record PrefixComponent
{
    public ComponentKind Kind { get; init; }

    public string Version { get; init; } = string.Empty;

    /// <summary>Copied DLLs, relative to the Wine prefix with <c>/</c> separators (e.g. <c>drive_c/windows/system32/d3d11.dll</c>).</summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary>DLL names set to <c>native</c> in <c>HKCU\Software\Wine\DllOverrides</c>.</summary>
    public IReadOnlyList<string> Overrides { get; init; } = [];
}

/// <summary>One DLL to copy into a prefix.</summary>
public sealed record ComponentFile(string Source, string Target);

/// <summary>Where component DLLs go in a prefix, and which overrides they need.</summary>
public static class ComponentLayout
{
    public const string DllOverridesKey = @"HKEY_CURRENT_USER\Software\Wine\DllOverrides";

    /// <summary>The marker the installer writes into each component directory.</summary>
    public const string InstalledMarker = ".vintner-installed";

    private static readonly string[] Dirs32 = ["x32", "x86"];

    public static string Name(ComponentKind kind) => kind switch
    {
        ComponentKind.Dxvk => "DXVK",
        ComponentKind.Vkd3dProton => "VKD3D-Proton",
        ComponentKind.DxvkNvapi => "DXVK-NVAPI",
        _ => kind.ToString(),
    };

    /// <summary>Directory name under the components root.</summary>
    public static string DirectoryName(ComponentKind kind) => kind.ToString().ToLowerInvariant();

    /// <summary>A component directory has DLLs in <c>x64/</c>.</summary>
    public static bool IsValid(string directory) =>
        Directory.Exists(Path.Combine(directory, "x64")) && Directory.EnumerateFiles(Path.Combine(directory, "x64"), "*.dll").Any();

    /// <summary>
    /// Files to copy: in a 64-bit prefix <c>x64/</c> goes to <c>system32</c> and <c>x32/</c> (or <c>x86/</c>)
    /// to <c>syswow64</c>; in a 32-bit prefix the 32-bit DLLs go to <c>system32</c>.
    /// </summary>
    public static IReadOnlyList<ComponentFile> Plan(string componentDirectory, bool is64Bit)
    {
        var files = new List<ComponentFile>();
        void Add(string? directory, string target)
        {
            if (directory is null || !Directory.Exists(directory))
            {
                return;
            }

            foreach (var dll in Directory.EnumerateFiles(directory, "*.dll").Order(StringComparer.Ordinal))
            {
                files.Add(new ComponentFile(dll, $"drive_c/windows/{target}/{System.IO.Path.GetFileName(dll).ToLowerInvariant()}"));
            }
        }

        var x32 = Dirs32.Select(d => Path.Combine(componentDirectory, d)).FirstOrDefault(Directory.Exists);
        if (is64Bit)
        {
            Add(Path.Combine(componentDirectory, "x64"), "system32");
            Add(x32, "syswow64");
        }
        else
        {
            Add(x32, "system32");
        }

        return files;
    }

    /// <summary>DLL override names (file names without <c>.dll</c>).</summary>
    public static IReadOnlyList<string> Overrides(IEnumerable<ComponentFile> files) =>
        files.Select(f => System.IO.Path.GetFileNameWithoutExtension(f.Target)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

    /// <summary>A prefix is 64-bit when it has <c>windows/syswow64</c>.</summary>
    public static bool Is64Bit(string winePrefix) => Directory.Exists(Path.Combine(winePrefix, "drive_c", "windows", "syswow64"));

    /// <summary>Lists downloaded components, newest first per kind.</summary>
    public static IReadOnlyList<InstalledComponent> Discover(string root)
    {
        var found = new List<InstalledComponent>();
        foreach (var kind in Enum.GetValues<ComponentKind>())
        {
            var directory = Path.Combine(root, DirectoryName(kind));
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (var path in Directory.EnumerateDirectories(directory))
            {
                var name = System.IO.Path.GetFileName(path);
                if (!name.StartsWith('.') && IsValid(path))
                {
                    found.Add(new InstalledComponent(kind, ReadVersion(path), path));
                }
            }
        }

        return found
            .OrderBy(c => c.Kind)
            .ThenByDescending(c => c.Version, RunnerVersion.Comparer)
            .ToList();
    }

    /// <summary>The release tag from the install marker (without a leading <c>v</c>), else the version in the directory name.</summary>
    private static string ReadVersion(string path)
    {
        try
        {
            var marker = Path.Combine(path, InstalledMarker);
            if (File.Exists(marker) && JsonElement.Parse(File.ReadAllText(marker)).TryGetProperty("Tag", out var tag)
                                    && tag.GetString() is { Length: > 0 } text)
            {
                return text.TrimStart('v');
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Fall back to the directory name.
        }

        var name = System.IO.Path.GetFileName(path);
        var dash = name.LastIndexOf('-');
        return (dash >= 0 ? name[(dash + 1)..] : name).TrimStart('v');
    }
}
