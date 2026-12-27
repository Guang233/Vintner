using System.Globalization;

namespace Vintner.Core.Launching;

/// <summary>How an option is edited.</summary>
public enum LaunchOptionKind
{
    /// <summary>On or off.</summary>
    Switch,

    /// <summary>One of <see cref="LaunchOption.Choices"/> (other values typed into the line are kept).</summary>
    Choice,

    /// <summary>A number between <see cref="LaunchOption.Minimum"/> and <see cref="LaunchOption.Maximum"/>.</summary>
    Number,

    /// <summary>Width and height, as <c>1920x1080</c>.</summary>
    Size,
}

/// <summary>Option groups, in display order.</summary>
public enum LaunchOptionGroup
{
    Display,
    Compatibility,
    Input,
    Performance,
    Upscaling,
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

    /// <summary>An NVIDIA GPU.</summary>
    Nvidia,

    /// <summary>An NVIDIA GPU next to another one (PRIME render offload).</summary>
    HybridNvidia,

    /// <summary>Two GPUs, none of them NVIDIA (Mesa's <c>DRI_PRIME</c>).</summary>
    HybridMesa,
}

/// <summary>
/// One entry of the graphical launch options:
/// how to read its value from a <see cref="LaunchOptionsLine"/> and how to write it back.
/// Values are strings: <c>"1"</c> for a switch that is on, null when the option is absent.
/// </summary>
public sealed record LaunchOption(string Id, LaunchOptionGroup Group, LaunchOptionScope Scope, LaunchOptionKind Kind)
{
    public const string On = "1";

    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>Shown without asking for more options.</summary>
    public bool Common { get; init; }

    /// <summary>The choices have names of their own (<c>LaunchOption.{Id}.{choice}</c>) instead of being shown as written.</summary>
    public bool NamedChoices { get; init; }

    /// <summary>The smallest number accepted (<see cref="LaunchOptionKind.Number"/>).</summary>
    public int Minimum { get; init; } = 1;

    public int Maximum { get; init; } = int.MaxValue;

    /// <summary>The number may have a fraction (<c>1.5</c>).</summary>
    public bool Fraction { get; init; }

    /// <summary>A typical number, shown in the empty field.</summary>
    public string Example { get; init; } = "60";

    /// <summary>The variable is read by this library of the build (below <c>files/lib/wine</c>), not by its script.</summary>
    public string? Library { get; init; }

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

    /// <summary>Whether <paramref name="value"/> is a valid value for this number option.</summary>
    public bool IsNumber(string? value) =>
        decimal.TryParse(value, Fraction ? NumberStyles.AllowDecimalPoint : NumberStyles.None, CultureInfo.InvariantCulture, out var number)
        && number >= Minimum && number <= Maximum && number > (Fraction ? 0 : -1);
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

    private static readonly string[] Filter = ["-F", "--filter"];
    private static readonly string[] Scaler = ["-S", "--scaler"];
    private static readonly string[] Fullscreen = ["-f", "--fullscreen"];
    private static readonly string[] OutputWidth = ["-W", "--output-width"];
    private static readonly string[] OutputHeight = ["-H", "--output-height"];

    public static IReadOnlyList<LaunchOption> All { get; } =
    [
        // ---- Display: gamescope ----
        new(Gamescope, LaunchOptionGroup.Display, LaunchOptionScope.Linux, LaunchOptionKind.Switch)
        {
            Common = true,
            Program = "gamescope",
            Syntax = "gamescope … --",
            Read = line => line.Gamescope ? LaunchOption.On : null,
            Write = (line, value) => line.Gamescope = value is not null,
        },
        GamescopeSize("gamescope-output", "-W", "--output-width", "-H", "--output-height") with { Common = true },
        GamescopeSize("gamescope-game", "-w", "--nested-width", "-h", "--nested-height") with { Common = true },
        GamescopeFlag("gamescope-fullscreen", Fullscreen) with { Common = true },
        GamescopeChoice("gamescope-filter", ["linear", "nearest", "fsr", "nis", "sgsr", "pixel"], Filter) with { Common = true },
        GamescopeNumber("gamescope-sharpness", "--sharpness", "--fsr-sharpness") with { Common = true, Minimum = 0, Maximum = 20, Example = "2" },
        GamescopeChoice("gamescope-scaler", ["auto", "integer", "fit", "fill", "stretch"], Scaler),
        GamescopeNumber("gamescope-max-scale", "-m", "--max-scale") with { Fraction = true, Minimum = 0, Example = "2" },
        GamescopeFlag("gamescope-borderless", "-b", "--borderless"),
        GamescopeFlag("gamescope-force-fullscreen", "--force-windows-fullscreen"),
        GamescopeNumber("gamescope-display", "--display-index") with { Minimum = 0, Example = "0" },
        GamescopeNumber("gamescope-fps", "-r", "--nested-refresh"),
        GamescopeNumber("gamescope-fps-unfocused", "-o", "--nested-unfocused-refresh") with { Example = "30" },
        GamescopeFlag("gamescope-vrr", "--adaptive-sync"),
        GamescopeFlag("gamescope-hdr", "--hdr-enabled"),
        GamescopeFlag("gamescope-mangoapp", "--mangoapp") with { Program = "mangoapp" },
        GamescopeFlag("gamescope-grab-cursor", "--force-grab-cursor"),
        GamescopeFlag("gamescope-grab-keyboard", "-g", "--grab"),
        GamescopeNumber("gamescope-mouse", "-s", "--mouse-sensitivity") with { Fraction = true, Minimum = 0, Example = "1.5" },
        GamescopeChoice("gamescope-backend", ["wayland", "sdl"], "--backend"),
        EnvironmentSwitch("proton-wayland", LaunchOptionGroup.Display, LaunchOptionScope.Proton, "PROTON_ENABLE_WAYLAND") with { Common = true },
        EnvironmentSwitch("proton-hdr", LaunchOptionGroup.Display, LaunchOptionScope.Proton, "PROTON_ENABLE_HDR"),
        EnvironmentSwitch("proton-integer-scaling", LaunchOptionGroup.Display, LaunchOptionScope.Proton, "WINE_FULLSCREEN_INTEGER_SCALING")
            with { Library = "x86_64-unix/win32u.so" },

        // ---- Compatibility ----
        EnvironmentSwitch("proton-wined3d", LaunchOptionGroup.Compatibility, LaunchOptionScope.Proton, "PROTON_USE_WINED3D") with { Common = true },
        EnvironmentSwitch("proton-media-gst", LaunchOptionGroup.Compatibility, LaunchOptionScope.Proton, "PROTON_MEDIA_FORCE_GST")
            with { Common = true, Library = "x86_64-windows/mfmp4srcsnk.dll" },
        EnvironmentSwitch("proton-d3d8", LaunchOptionGroup.Compatibility, LaunchOptionScope.Proton, "PROTON_DXVK_D3D8"),
        EnvironmentSwitch("proton-d7vk", LaunchOptionGroup.Compatibility, LaunchOptionScope.Proton, "PROTON_D7VK_DDRAW"),
        EnvironmentSwitch("proton-no-d7vk", LaunchOptionGroup.Compatibility, LaunchOptionScope.Proton, "PROTON_NO_D7VK"),
        EnvironmentSwitch("proton-no-d3d11", LaunchOptionGroup.Compatibility, LaunchOptionScope.Proton, "PROTON_NO_D3D11"),
        EnvironmentSwitch("proton-no-d3d10", LaunchOptionGroup.Compatibility, LaunchOptionScope.Proton, "PROTON_NO_D3D10"),
        EnvironmentSwitch("proton-old-gl", LaunchOptionGroup.Compatibility, LaunchOptionScope.Proton, "PROTON_OLD_GL_STRING"),
        EnvironmentSwitch("proton-heap-delay", LaunchOptionGroup.Compatibility, LaunchOptionScope.Proton, "PROTON_HEAP_DELAY_FREE"),
        EnvironmentSwitch("proton-hide-nvidia", LaunchOptionGroup.Compatibility, LaunchOptionScope.Proton, "PROTON_HIDE_NVIDIA_GPU") with { Hardware = LaunchOptionHardware.Nvidia },
        EnvironmentSwitch("proton-no-nvapi", LaunchOptionGroup.Compatibility, LaunchOptionScope.Proton, "PROTON_DISABLE_NVAPI") with { Hardware = LaunchOptionHardware.Nvidia },
        EnvironmentSwitch("proton-no-ntsync", LaunchOptionGroup.Compatibility, LaunchOptionScope.Proton, "PROTON_NO_NTSYNC"),
        EnvironmentSwitch("proton-no-fsync", LaunchOptionGroup.Compatibility, LaunchOptionScope.Proton, "PROTON_NO_FSYNC"),
        EnvironmentSwitch("proton-no-esync", LaunchOptionGroup.Compatibility, LaunchOptionScope.Proton, "PROTON_NO_ESYNC"),

        // ---- Controllers and windows ----
        EnvironmentSwitch("proton-sdl", LaunchOptionGroup.Input, LaunchOptionScope.Proton, "PROTON_PREFER_SDL") with { Common = true },
        EnvironmentSwitch("proton-no-steaminput", LaunchOptionGroup.Input, LaunchOptionScope.Proton, "PROTON_NO_STEAMINPUT"),
        EnvironmentSwitch("proton-no-decoration", LaunchOptionGroup.Input, LaunchOptionScope.Proton, "PROTON_NO_WM_DECORATION"),

        // ---- Performance and GPU ----
        Wrapper("gamemode", "gamemoderun") with { Common = true },
        Wrapper("mangohud", "mangohud", "gamemoderun") with { Common = true },
        new("dxvk-hud", LaunchOptionGroup.Performance, LaunchOptionScope.Wine, LaunchOptionKind.Choice)
        {
            Choices = ["fps", "fps,frametimes", "devinfo,fps,frametimes,gpuload", "full"],
            Syntax = "DXVK_HUD=",
            Read = line => line.GetEnvironment("DXVK_HUD") is { Length: > 0 } value && value != "0" ? value : null,
            Write = (line, value) => line.SetEnvironment("DXVK_HUD", value),
        },
        EnvironmentNumber("dxvk-fps", "DXVK_FRAME_RATE") with { Common = true },
        EnvironmentNumber("vkd3d-fps", "VKD3D_FRAME_RATE"),
        new("nvidia-prime", LaunchOptionGroup.Performance, LaunchOptionScope.Linux, LaunchOptionKind.Switch)
        {
            Common = true,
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
        EnvironmentSwitch("dri-prime", LaunchOptionGroup.Performance, LaunchOptionScope.Linux, "DRI_PRIME")
            with { Common = true, Hardware = LaunchOptionHardware.HybridMesa },

        // ---- Upscalers built into newer games ----
        EnvironmentSwitch("proton-fsr4", LaunchOptionGroup.Upscaling, LaunchOptionScope.Proton, "PROTON_FSR4_UPGRADE"),
        EnvironmentSwitch("proton-dlss", LaunchOptionGroup.Upscaling, LaunchOptionScope.Proton, "PROTON_DLSS_UPGRADE") with { Hardware = LaunchOptionHardware.Nvidia },
        EnvironmentSwitch("proton-xess", LaunchOptionGroup.Upscaling, LaunchOptionScope.Proton, "PROTON_XESS_UPGRADE"),
        EnvironmentSwitch("proton-optiscaler", LaunchOptionGroup.Upscaling, LaunchOptionScope.Proton, "PROTON_USE_OPTISCALER"),
    ];

    /// <summary>
    /// Enlarges the picture of an old game to the whole screen: the gamescope settings for it in one choice.
    /// gamescope scales the game's window by its own size, so the game's resolution is not needed.
    /// </summary>
    /// <param name="screen">The size of the screen in pixels; null when it is not known.</param>
    public static LaunchOption Upscale(Func<(int Width, int Height)?> screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return new("upscale", LaunchOptionGroup.Display, LaunchOptionScope.Linux, LaunchOptionKind.Choice)
        {
            Common = true,
            NamedChoices = true,
            Choices = ["sharp", "smooth", "pixel"],
            Program = "gamescope",
            Syntax = "gamescope -f -F",
            Read = line => !line.Gamescope || !line.HasGamescopeFlag(Fullscreen)
                ? null
                : (line.GetGamescopeValue(Filter), line.GetGamescopeValue(Scaler)) switch
                {
                    ("fsr", null) => "sharp",
                    ("linear", null) => "smooth",
                    ("nearest", "integer") => "pixel",
                    _ => null,
                },
            Write = (line, value) =>
            {
                if (value is null)
                {
                    line.SetGamescopeValue(null, Filter);
                    line.SetGamescopeValue(null, Scaler);
                    line.SetGamescopeValue(null, OutputWidth);
                    line.SetGamescopeValue(null, OutputHeight);
                    line.SetGamescopeValue(null, "--sharpness", "--fsr-sharpness");
                    line.SetGamescopeFlag(false, Fullscreen);

                    // Other settings of gamescope are the user's own and keep it on.
                    line.Gamescope = line.GamescopeArguments.Count > 0;
                    return;
                }

                line.Gamescope = true;
                if (screen() is var (width, height) && line.GetGamescopeValue(OutputWidth) is null && line.GetGamescopeValue(OutputHeight) is null)
                {
                    line.SetGamescopeValue(width.ToString(CultureInfo.InvariantCulture), OutputWidth);
                    line.SetGamescopeValue(height.ToString(CultureInfo.InvariantCulture), OutputHeight);
                }

                line.SetGamescopeFlag(true, Fullscreen);
                line.SetGamescopeValue(value switch { "pixel" => "nearest", "smooth" => "linear", _ => "fsr" }, Filter);
                line.SetGamescopeValue(value == "pixel" ? "integer" : null, Scaler);
            },
        };
    }

    public static LaunchOption? Find(string id) => All.FirstOrDefault(o => o.Id == id);

    /// <summary>Whether <paramref name="value"/> is a valid width or height (a positive whole number).</summary>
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

    private static LaunchOption EnvironmentNumber(string id, string name) =>
        new(id, LaunchOptionGroup.Performance, LaunchOptionScope.Wine, LaunchOptionKind.Number)
        {
            Syntax = name + "=",
            Read = line => line.GetEnvironment(name) is { Length: > 0 } value && value != "0" ? value : null,
            Write = (line, value) => line.SetEnvironment(name, value),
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
