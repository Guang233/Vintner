namespace Vintner.Core.Installation;

/// <summary>What was found when opening an archive (docs/modules/04-installation.md §4).</summary>
public sealed record ArchiveInspection
{
    public required string Path { get; init; }

    /// <summary>Encodings for file names, best first; a single entry when names are Unicode.</summary>
    public required IReadOnlyList<EncodingCandidate> Encodings { get; init; }

    /// <summary>Only zip stores code-page file names; other formats use Unicode.</summary>
    public bool HasCodePageNames { get; init; }

    public int FileCount { get; init; }

    public long TotalSize { get; init; }

    /// <summary>A password is needed (and the given one, if any, was wrong).</summary>
    public bool NeedsPassword { get; init; }

    /// <summary>Common top-level directory of all entries, if any (e.g. <c>Game/</c>).</summary>
    public string? RootDirectory { get; init; }
}

/// <summary>Opens and extracts game archives: zip, 7z, rar, including multi-volume sets.</summary>
public interface IGameArchiveService
{
    /// <summary>True for supported archive files (by extension or signature).</summary>
    bool IsArchive(string path);

    /// <exception cref="InvalidDataException">Not a supported or a damaged archive.</exception>
    Task<ArchiveInspection> InspectAsync(string path, string? password = null, CancellationToken cancellationToken = default);

    /// <summary>Extracts every file; entries escaping <paramref name="destination"/> are rejected.</summary>
    /// <exception cref="InvalidDataException">Damaged archive, wrong password or unsafe entry.</exception>
    Task ExtractAsync(
        string path, string destination, string encoding, string? password, IProgress<double>? progress, CancellationToken cancellationToken = default);
}
