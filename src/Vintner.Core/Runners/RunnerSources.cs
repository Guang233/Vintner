using System.Reflection;
using System.Runtime.Intrinsics.X86;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Vintner.Core.Net;

namespace Vintner.Core.Runners;

/// <summary>A download source of runners, defined in <c>runner-sources.json</c> (docs/modules/02-runners.md §3).</summary>
public sealed record RunnerSource
{
    public required string Id { get; init; }

    public required RunnerType Type { get; init; }

    public required string Family { get; init; }

    /// <summary>GitHub repository, <c>owner/name</c>.</summary>
    public required string Repo { get; init; }

    /// <summary>Only releases whose tag matches are listed (several sources may share a repository).</summary>
    public string? TagPattern { get; init; }

    public bool Deprecated { get; init; }

    /// <summary>Set for DXVK and similar: installed into prefixes rather than run (docs/modules/02-runners.md §8).</summary>
    public ComponentKind? Component { get; init; }

    public IReadOnlyList<RunnerSourceVariant> Variants { get; init; } = [];

    public ChecksumSpec? Checksum { get; init; }

    public bool Matches(ReleaseInfo release) =>
        TagPattern is null || Regex.IsMatch(release.Tag, TagPattern, RegexOptions.None, TimeSpan.FromSeconds(1));

    public ReleaseAsset? FindAsset(ReleaseInfo release, string variantId)
    {
        ArgumentNullException.ThrowIfNull(release);
        var variant = Variants.FirstOrDefault(v => v.Id == variantId);
        return variant is null
            ? null
            : release.Assets.FirstOrDefault(a => Regex.IsMatch(a.Name, variant.AssetPattern, RegexOptions.None, TimeSpan.FromSeconds(1)));
    }

    /// <summary>The checksum file for an asset, or null when the source publishes none.</summary>
    public ReleaseAsset? FindChecksumAsset(ReleaseInfo release, ReleaseAsset asset)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(asset);
        if (Checksum is null)
        {
            return null;
        }

        if (Checksum.ListAsset is { } list)
        {
            return release.Assets.FirstOrDefault(a => a.Name == list);
        }

        if (Checksum.SidecarSuffix is { } suffix)
        {
            // Most projects name it after the stem (GE-Proton11-16-x86_64.sha512sum), some after the file (….tar.gz.sha512sum).
            var stem = ArchiveStem(asset.Name);
            return release.Assets.FirstOrDefault(a => a.Name == stem + suffix)
                   ?? release.Assets.FirstOrDefault(a => a.Name == asset.Name + suffix);
        }

        return null;
    }

    /// <summary>The first variant the CPU supports.</summary>
    public RunnerSourceVariant? RecommendedVariant(bool supportsX86V3) =>
        Variants.FirstOrDefault(v => v.Requires is null || (v.Requires == "x86-64-v3" && supportsX86V3));

    /// <summary>File name without <c>.tar.gz</c>/<c>.tar.xz</c>/<c>.tar.zst</c>/<c>.tar</c>.</summary>
    public static string ArchiveStem(string name)
    {
        foreach (var ext in new[] { ".tar.gz", ".tar.xz", ".tar.zst", ".tgz", ".tar" })
        {
            if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                return name[..^ext.Length];
            }
        }

        return Path.GetFileNameWithoutExtension(name);
    }
}

public sealed record RunnerSourceVariant
{
    public required string Id { get; init; }

    /// <summary>Regular expression matched against asset names.</summary>
    public required string AssetPattern { get; init; }

    /// <summary>CPU requirement, currently only <c>x86-64-v3</c>.</summary>
    public string? Requires { get; init; }
}

public sealed record ChecksumSpec
{
    /// <summary><c>sha256</c> or <c>sha512</c>.</summary>
    public required string Algorithm { get; init; }

    /// <summary>Per-asset checksum file: archive name without extension (or the full name) + suffix.</summary>
    public string? SidecarSuffix { get; init; }

    /// <summary>One checksum file listing all assets of the release.</summary>
    public string? ListAsset { get; init; }
}

public static class RunnerSources
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly Lazy<IReadOnlyList<RunnerSource>> BuiltIn = new(LoadBuiltIn);

    public static IReadOnlyList<RunnerSource> All => BuiltIn.Value;

    public static IReadOnlyList<RunnerSource> Parse(string json) =>
        JsonSerializer.Deserialize<List<RunnerSource>>(json, JsonOptions) ?? [];

    /// <summary>
    /// True when the CPU implements x86-64-v3 (AVX2, BMI1/2, FMA, LZCNT, MOVBE). .NET does not
    /// expose MOVBE separately; every CPU with AVX2+BMI2+FMA has it.
    /// </summary>
    public static bool SupportsX86V3 =>
        Avx2.IsSupported && Bmi1.IsSupported && Bmi2.IsSupported && Fma.IsSupported && Lzcnt.IsSupported;

    /// <summary>Finds the hash for <paramref name="fileName"/> in a <c>sha*sum</c>-style file.</summary>
    public static string? FindChecksum(string checksumFile, string fileName)
    {
        ArgumentNullException.ThrowIfNull(checksumFile);
        string? single = null;
        var lines = checksumFile.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines)
        {
            var parts = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !IsHex(parts[0]))
            {
                continue;
            }

            if (parts.Length == 1)
            {
                single = parts[0];
                continue;
            }

            var name = parts[1].TrimStart('*');
            if (name.StartsWith("./", StringComparison.Ordinal))
            {
                name = name[2..];
            }

            if (Path.GetFileName(name) == fileName)
            {
                return parts[0].ToLowerInvariant();
            }
        }

        // A sidecar file with only the hash.
        return lines.Length == 1 ? single?.ToLowerInvariant() : null;
    }

    private static bool IsHex(string s) => s.Length >= 32 && s.All(Uri.IsHexDigit);

    private static List<RunnerSource> LoadBuiltIn()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("runner-sources.json")
                           ?? throw new InvalidOperationException("runner-sources.json is not embedded.");
        using var reader = new StreamReader(stream);
        return [.. Parse(reader.ReadToEnd())];
    }
}
