using System.Globalization;
using System.Text.RegularExpressions;

namespace Vintner.Core.Diagnostics;

/// <summary>
/// Graphics facts for launch logs (docs/modules/05-launch-and-tracking.md §7): GPUs with their
/// kernel drivers, the NVIDIA driver version, installed Vulkan drivers and the kernel. Read from
/// <c>/sys</c> and <c>/proc</c>, no external tools.
/// </summary>
public static partial class GraphicsInfo
{
    private static readonly Lazy<IReadOnlyList<string>> Cached = new(() => Collect("/"));

    /// <summary>Lines like <c>GPU:       AMD (1002:73bf) amdgpu</c>; cached per run.</summary>
    public static IReadOnlyList<string> Lines => OperatingSystem.IsLinux() ? Cached.Value : [];

    /// <param name="root">File system root (tests pass a fake tree).</param>
    public static IReadOnlyList<string> Collect(string root)
    {
        var lines = new List<string>();
        try
        {
            if (Read(Path.Combine(root, "proc/sys/kernel/osrelease")) is { } kernel)
            {
                lines.Add($"Kernel:    {kernel}");
            }

            foreach (var gpu in Gpus(root))
            {
                lines.Add($"GPU:       {gpu}");
            }

            if (Read(Path.Combine(root, "proc/driver/nvidia/version")) is { } nvidia && NvidiaVersion().Match(nvidia) is { Success: true } match)
            {
                lines.Add($"NVIDIA:    driver {match.Groups[1].Value}");
            }

            var icds = VulkanDrivers(root);
            lines.Add($"Vulkan:    {(icds.Count == 0 ? "no Vulkan driver found (DXVK/VKD3D cannot work)" : string.Join(", ", icds))}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lines.Add($"Graphics:  could not be read ({ex.Message})");
        }

        return lines;
    }

    private static readonly Lazy<IReadOnlyList<string>> CachedVendors = new(() => GpuVendors("/"));

    /// <summary>PCI vendor ids of the GPUs (<c>10de</c> NVIDIA, <c>8086</c> Intel, <c>1002</c> AMD); cached per run.</summary>
    public static IReadOnlyList<string> Vendors => OperatingSystem.IsLinux() ? CachedVendors.Value : [];

    /// <param name="root">File system root (tests pass a fake tree).</param>
    public static IReadOnlyList<string> GpuVendors(string root)
    {
        var drm = Path.Combine(root, "sys/class/drm");
        if (!Directory.Exists(drm))
        {
            return [];
        }

        try
        {
            return
            [
                .. Directory.EnumerateDirectories(drm, "card*").Where(d => CardName().IsMatch(Path.GetFileName(d))).Order(StringComparer.Ordinal)
                    .Select(card => Read(Path.Combine(card, "device", "vendor"))?.Replace("0x", string.Empty, StringComparison.Ordinal))
                    .OfType<string>(),
            ];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static IEnumerable<string> Gpus(string root)
    {
        var drm = Path.Combine(root, "sys/class/drm");
        if (!Directory.Exists(drm))
        {
            yield break;
        }

        foreach (var card in Directory.EnumerateDirectories(drm, "card*").Where(d => CardName().IsMatch(Path.GetFileName(d))).Order(StringComparer.Ordinal))
        {
            var device = Path.Combine(card, "device");
            var vendor = Read(Path.Combine(device, "vendor"))?.Replace("0x", string.Empty, StringComparison.Ordinal);
            var id = Read(Path.Combine(device, "device"))?.Replace("0x", string.Empty, StringComparison.Ordinal);
            var driverLink = Path.Combine(device, "driver");
            var driver = Directory.Exists(driverLink) ? Path.GetFileName(new DirectoryInfo(driverLink).ResolveLinkTarget(true)?.FullName ?? driverLink) : "no driver";
            var name = vendor switch
            {
                "1002" => "AMD",
                "10de" => "NVIDIA",
                "8086" => "Intel",
                "1af4" => "virtio",
                "15ad" => "VMware",
                _ => "vendor " + vendor,
            };
            yield return string.Create(CultureInfo.InvariantCulture, $"{name} ({vendor}:{id}) {driver}");
        }
    }

    /// <summary>Vulkan ICD manifests, e.g. <c>radeon</c>, <c>nvidia</c>, <c>lvp (software)</c>.</summary>
    private static List<string> VulkanDrivers(string root)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var directory in new[] { "usr/share/vulkan/icd.d", "etc/vulkan/icd.d" })
        {
            var path = Path.Combine(root, directory);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*.json"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                name = IcdSuffix().Replace(name, string.Empty);
                names.Add(name == "lvp" ? "lvp (software rendering)" : name);
            }
        }

        return [.. names];
    }

    private static string? Read(string path) => File.Exists(path) ? File.ReadAllText(path).Trim() : null;

    [GeneratedRegex(@"^card\d+$")]
    private static partial Regex CardName();

    [GeneratedRegex(@"Kernel Module(?: for [\w.]+)?\s+([\d.]+)")]
    private static partial Regex NvidiaVersion();

    [GeneratedRegex(@"_icd(\.[\w]+)*$")]
    private static partial Regex IcdSuffix();
}
