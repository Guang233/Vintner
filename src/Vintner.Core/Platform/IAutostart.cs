namespace Vintner.Core.Platform;

/// <summary>
/// Starts Vintner, minimized, when the user signs in. The system's own list of such programs is
/// the only record of the choice (there is no copy in the settings file), because the user can
/// also change it there, for example in Task Manager.
/// </summary>
public interface IAutostart
{
    /// <summary>Whether the system will start this copy of Vintner.</summary>
    bool IsEnabled { get; }

    void SetEnabled(bool enabled);
}
