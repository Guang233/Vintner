using Vintner.Core.Games;

namespace Vintner.Core.Launching;

/// <summary>Supplies runner/prefix information for Wine/Proton games (implemented on Linux).</summary>
public interface ILaunchContextProvider
{
    /// <summary>Returns the context for a translated game, or null for other games.</summary>
    /// <exception cref="LaunchException">No usable runner or prefix.</exception>
    Task<RunnerLaunchContext?> GetContextAsync(Game game, CancellationToken cancellationToken = default);

    /// <summary>Finds wrapper programs (gamemoderun, mangohud, gamescope) in PATH.</summary>
    string? FindProgram(string name);
}
