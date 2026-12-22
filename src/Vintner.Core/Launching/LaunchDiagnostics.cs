namespace Vintner.Core.Launching;

/// <summary>
/// Logging variables for games run through Wine/Proton (docs/modules/05-launch-and-tracking.md §7).
/// Proton switches all logging off unless these are set (<c>WINEDEBUG=-all</c>); Vintner keeps
/// Wine's errors and DXVK's device summary in every launch log, and a debug launch adds what
/// <c>PROTON_LOG=1</c> would, written to the launch log instead of <c>~/steam-*.log</c>.
/// The game's own settings override all of them.
/// </summary>
public static class LaunchDiagnostics
{
    /// <summary>
    /// Wine's <c>err</c> messages (missing DLLs, crashes) and the text of message boxes, where games say
    /// why they cannot start; the noisy <c>fixme</c> ones are off.
    /// </summary>
    public const string DefaultWineDebug = "fixme-all,+msgbox";

    /// <summary>What Proton uses for <c>PROTON_LOG=1</c>: exceptions with unwinding, loaded DLLs, debug strings.</summary>
    public const string DebugWineDebug = "+timestamp,+pid,+tid,+seh,+unwind,+threadname,+debugstr,+loaddll,+mscoree,+msgbox";

    public static IReadOnlyDictionary<string, string> Environment(bool debug) => debug
        ? new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["WINEDEBUG"] = DebugWineDebug,
            ["DXVK_LOG_LEVEL"] = "info",
            ["DXVK_NVAPI_LOG_LEVEL"] = "info",
            ["DXVK_LOG_PATH"] = "none",
            ["VKD3D_DEBUG"] = "warn",
            ["VKD3D_SHADER_DEBUG"] = "fixme",
            ["WINE_MONO_TRACE"] = "E:System.NotImplementedException",
        }
        : new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["WINEDEBUG"] = DefaultWineDebug,

            // Adapter, driver and feature level at startup, then only problems; to stderr only,
            // not as d3d11.log next to the game.
            ["DXVK_LOG_LEVEL"] = "info",
            ["DXVK_LOG_PATH"] = "none",
            ["VKD3D_DEBUG"] = "err",
        };
}
