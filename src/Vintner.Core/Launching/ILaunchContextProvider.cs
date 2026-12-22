using Vintner.Core.Games;

namespace Vintner.Core.Launching;

/// <summary>Supplies runner/prefix information for Wine/Proton games (implemented on Linux).</summary>
public interface ILaunchContextProvider
{
    /// <summary>Returns the context for a translated game, or null for other games.</summary>
    /// <exception cref="LaunchException">No usable runner or prefix.</exception>
    Task<RunnerLaunchContext?> GetContextAsync(Game game, CancellationToken cancellationToken = default);

    /// <summary>Creates the game's prefix before the first launch when Wine would otherwise ask questions meanwhile.</summary>
    /// <exception cref="LaunchException">No usable runner or prefix.</exception>
    Task PrepareAsync(Game game, CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>Finds wrapper programs (gamemoderun, mangohud, gamescope) in PATH.</summary>
    string? FindProgram(string name);
}

/// <summary>Builds the command that asks Steam to start an app (implemented by the Steam service).</summary>
public interface ISteamLaunchProvider
{
    /// <summary>The command for the Steam installation that owns the game, or null when Steam is not found.</summary>
    IReadOnlyList<string>? GetLaunchCommand(Game game);
}
