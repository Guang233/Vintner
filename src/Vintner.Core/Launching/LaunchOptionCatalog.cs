using System.Globalization;

namespace Vintner.Core.Launching;

/// <summary>How an option is edited.</summary>
public enum LaunchOptionKind
{
    /// <summary>On or off.</summary>
    Switch,

    /// <summary>One of <see cref="LaunchOption.Choices"/> (other values typed into the line are kept).</summary>
    Choice,

    /// <summary>A whole number.</summary>
    Number,

    /// <summary>Width and height, as <c>1920x1080</c>.</summary>
    Size,
}

/// <summary>Option groups, in display order.</summary>
public enum LaunchOptionGroup
{
    Display,
    Proton,
    Graphics,
    Performance,
}

/// <summary>Which games an option applies to.</summary>
public enum LaunchOptionScope
{
    /// <summary>Every game started on Linux.</summary>
    Linux,

    /// <summary>Windows games, through Wine or Proton.</summary>
    Wine,

    /// <summary>Windows games through Proton only.</summary>
    Proton,
}

/// <summary>Hardware an option needs to be useful.</summary>
public enum LaunchOptionHardware
{
    Any,

    /// <summary>An NVIDIA GPU next to another one (PRIME render offload).</summary>
    HybridNvidia,

    /// <summary>Two GPUs, none of them NVIDIA (Mesa's <c>DRI_PRIME</c>).</summary>
    HybridMesa,
}

/// <summary>
/// One entry of the graphical launch options (docs/modules/05-launch-and-tracking.md §2.3.1):
/// how to read its value from a <see cref="LaunchOptionsLine"/> and how to write it back.
/// Values are strings: <c>"1"</c> for a switch that is on, null when the option is absent.
/// </summary>
public sealed record LaunchOption(string Id, LaunchOptionGroup Group, LaunchOptionScope Scope, LaunchOptionKind Kind)
{
    public const string On = "1";

    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>Only meaningful while gamescope is on (a gamescope argument).</summary>
    public bool NeedsGamescope { get; init; }

    /// <summary>A program the option runs, checked on the system (<c>gamescope</c>, <c>gamemoderun</c>, …).</summary>
    public string? Program { get; init; }

    /// <summary>The variable a plain environment switch sets.</summary>
    public string? Variable { get; init; }

    public LaunchOptionHardware Hardware { get; init; }

    /// <summary>What the option writes, shown next to it (<c>PROTON_ENABLE_WAYLAND=1</c>, <c>-S</c>).</summary>
    public required string Syntax { get; init; }

    public required Func<LaunchOptionsLine, string?> Read { get; init; }

    public required Action<LaunchOptionsLine, string?> Write { get; init; }
}

/// <summary>The options the editor offers: common Proton, DXVK, gamescope and wrapper settings.</summary>
public static class LaunchOptionCatalog
{
    public const string Gamescope = "gamescope";

    private static readonly (string Name, string Value)[] NvidiaPrime =
    [
        ("__NV_PRIME_RENDER_OFFLOAD", "1"),
        ("__VK_LAYER_NV_optimus", "NVIDIA_only"),
        ("__GLX_VENDOR_LIBRARY_NAME", "nvidia"),
    ];

    public static IReadOnlyList<LaunchOption> All { get; } =
    [
        // ---- Display: gamescope ----
        new(Gamescope, LaunchOptionGroup.Display, LaunchOptionScope.Linux, LaunchOptionKind.Switch)
        {
            Program = "gamescope",
            Syntax = "gamescope … --",
            Read = line => line.Gamescope ? LaunchOption.On : null,
            Write = (line, value) => line.Gamescope = value is not null,
        },
        GamescopeSize("gamescope-output", "-W", "--output-width", "-H", "--output-height"),
        GamescopeSize("gamescope-game", "-w", "--nested-width", "-h", "--nested-height"),
        GamescopeFlag("gamescope-fullscreen", "-f", "--fullscreen"),
        GamescopeFlag("gamescope-borderless", "-b", "--borderless"),
        GamescopeChoice("gamescope-scaler", ["auto", "integer", "fit", "fill", "stretch"], "-S", "--scaler"),
        GamescopeChoice("gamescope-filter", ["linear", "nearest", "fsr", "nis", "pixel"], "-F", "--filter"),
        GamescopeNumber("gamescope-fps", "-r", "--nested-refresh"),
        GamescopeFlag("gamescope-grab-cursor", "--force-grab-cursor"),
        GamescopeFlag("gamescope-hdr", "--hdr-enabled"),

        // ---- Proton ----
        EnvironmentSwitch("proton-wayland", LaunchOptionGroup.Proton, LaunchOptionScope.Proton, "PROTON_ENABLE_WAYLAND"),
        EnvironmentSwitch("proton-wined3d", LaunchOptionGroup.Proton, LaunchOptionScope.Proton, "PROTON_USE_WINED3D"),
        EnvironmentSwitch("proton-no-ntsync", LaunchOptionGroup.Proton, LaunchOptionScope.Proton, "PROTON_NO_NTSYNC"),
        EnvironmentSwitch("proton-no-fsync", LaunchOptionGroup.Proton, LaunchOptionScope.Proton, "PROTON_NO_FSYNC"),
        EnvironmentSwitch("proton-no-esync", LaunchOptionGroup.Proton, LaunchOptionScope.Proton, "PROTON_NO_ESYNC"),
        EnvironmentSwitch("proton-hdr", LaunchOptionGroup.Proton, LaunchOptionScope.Proton, "PROTON_ENABLE_HDR"),

        // ---- Graphics: DXVK (Proton, or Wine with DXVK installed) ----
        new("dxvk-hud", LaunchOptionGroup.Graphics, LaunchOptionScope.Wine, LaunchOptionKind.Choice)
        {
            Choices = ["fps", "fps,frametimes", "devinfo,fps,frametimes,gpuload", "full"],
            Syntax = "DXVK_HUD=",
            Read = line => line.GetEnvironment("DXVK_HUD") is { Length: > 0 } value && value != "0" ? value : null,
            Write = (line, value) => line.SetEnvironment("DXVK_HUD", value),
        },
        new("dxvk-fps", LaunchOptionGroup.Graphics, LaunchOptionScope.Wine, LaunchOptionKind.Number)
        {
            Syntax = "DXVK_FRAME_RATE=",
            Read = line => line.GetEnvironment("DXVK_FRAME_RATE") is { Length: > 0 } value && value != "0" ? value : null,
            Write = (line, value) => line.SetEnvironment("DXVK_FRAME_RATE", value),
        },

        // ---- Performance ----
        Wrapper("gamemode", "gamemoderun"),
        Wrapper("mangohud", "mangohud", "gamemoderun"),
        new("nvidia-prime", LaunchOptionGroup.Performance, LaunchOptionScope.Linux, LaunchOptionKind.Switch)
        {
            Hardware = LaunchOptionHardware.HybridNvidia,
            Syntax = "__NV_PRIME_RENDER_OFFLOAD=1 …",
            Read = line => line.GetEnvironment(NvidiaPrime[0].Name) == "1" ? LaunchOption.On : null,
            Write = (line, value) =>
            {
                foreach (var (name, on) in NvidiaPrime)
                {
                    line.SetEnvironment(name, value is null ? null : on);
                }
            },
        },
        EnvironmentSwitch("dri-prime", LaunchOptionGroup.Performance, LaunchOptionScope.Linux, "DRI_PRIME") with { Hardware = LaunchOptionHardware.HybridMesa },
    ];

    public static LaunchOption? Find(string id) => All.FirstOrDefault(o => o.Id == id);

    /// <summary>Whether <paramref name="value"/> is a valid value for a number option (a positive whole number).</summary>
    public static bool IsNumber(string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0;

    /// <summary><c>1920x1080</c> → (1920, 1080); either side may be empty.</summary>
    public static (string Width, string Height) SplitSize(string? value)
    {
        var parts = (value ?? string.Empty).Split('x', 2);
        return (parts[0], parts.Length > 1 ? parts[1] : string.Empty);
    }

    private static LaunchOption EnvironmentSwitch(string id, LaunchOptionGroup group, LaunchOptionScope scope, string name) =>
        new(id, group, scope, LaunchOptionKind.Switch)
        {
            Variable = name,
            Syntax = name + "=1",
            Read = line => line.GetEnvironment(name) is { Length: > 0 } value && value != "0" ? LaunchOption.On : null,
            Write = (line, value) => line.SetEnvironment(name, value is null ? null : "1"),
        };

    private static LaunchOption Wrapper(string id, string program, params string[] after) =>
        new(id, LaunchOptionGroup.Performance, LaunchOptionScope.Linux, LaunchOptionKind.Switch)
        {
            Program = program,
            Syntax = program,
            Read = line => line.HasWrapper(program) ? LaunchOption.On : null,
            Write = (line, value) => line.SetWrapper(program, value is not null, after),
        };

    private static LaunchOption GamescopeFlag(string id, params string[] names) =>
        new(id, LaunchOptionGroup.Display, LaunchOptionScope.Linux, LaunchOptionKind.Switch)
        {
            NeedsGamescope = true,
            Syntax = names[0],
            Read = line => line.HasGamescopeFlag(names) ? LaunchOption.On : null,
            Write = (line, value) => line.SetGamescopeFlag(value is not null, names),
        };

    private static LaunchOption GamescopeChoice(string id, IReadOnlyList<string> choices, params string[] names) =>
        new(id, LaunchOptionGroup.Display, LaunchOptionScope.Linux, LaunchOptionKind.Choice)
        {
            NeedsGamescope = true,
            Choices = choices,
            Syntax = names[0],
            Read = line => line.GetGamescopeValue(names) is { Length: > 0 } value ? value : null,
            Write = (line, value) => line.SetGamescopeValue(value, names),
        };

    private static LaunchOption GamescopeNumber(string id, params string[] names) =>
        new(id, LaunchOptionGroup.Display, LaunchOptionScope.Linux, LaunchOptionKind.Number)
        {
            NeedsGamescope = true,
            Syntax = names[0],
            Read = line => line.GetGamescopeValue(names) is { Length: > 0 } value ? value : null,
            Write = (line, value) => line.SetGamescopeValue(value, names),
        };

    private static LaunchOption GamescopeSize(string id, string width, string widthLong, string height, string heightLong) =>
        new(id, LaunchOptionGroup.Display, LaunchOptionScope.Linux, LaunchOptionKind.Size)
        {
            NeedsGamescope = true,
            Syntax = $"{width} {height}",
            Read = line =>
            {
                var w = line.GetGamescopeValue(width, widthLong);
                var h = line.GetGamescopeValue(height, heightLong);
                return w is null && h is null ? null : $"{w}x{h}";
            },
            Write = (line, value) =>
            {
                var (w, h) = SplitSize(value);
                line.SetGamescopeValue(value is null || w.Length == 0 ? null : w, width, widthLong);
                line.SetGamescopeValue(value is null || h.Length == 0 ? null : h, height, heightLong);
            },
        };
}
