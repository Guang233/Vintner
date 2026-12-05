using Vintner.Core.Launching;

namespace Vintner.Core.Games;

/// <summary>One way to start a game, e.g. the main executable or a configuration tool.</summary>
public sealed class LaunchProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid GameId { get; set; }

    public string Name { get; set; } = string.Empty;

    public bool IsDefault { get; set; }

    public int SortOrder { get; set; }

    /// <summary>Path relative to <see cref="Game.InstallDirectory"/>, or absolute.</summary>
    public string Executable { get; set; } = string.Empty;

    /// <summary>Arguments in shell-like syntax (quotes supported, no expansion).</summary>
    public string? Arguments { get; set; }

    /// <summary>Profile-level launch settings (inherits from the game).</summary>
    public LaunchSettings Settings { get; set; } = new();

    public string ResolveExecutablePath(string installDirectory) =>
        Path.IsPathRooted(Executable) ? Executable : Path.GetFullPath(Path.Combine(installDirectory, Executable));
}
