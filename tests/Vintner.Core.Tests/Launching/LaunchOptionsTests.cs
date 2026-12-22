using Vintner.Core.Games;
using Vintner.Core.Launching;

namespace Vintner.Core.Tests.Launching;

/// <summary>The launch options line behind the graphical editor (docs/modules/05-launch-and-tracking.md §2.4).</summary>
public sealed class LaunchOptionsTests
{
    private static string Toggle(string text, string id, string? value)
    {
        var line = LaunchOptionsLine.Parse(text);
        LaunchOptionCatalog.Find(id)!.Write(line, value);
        return line.ToString();
    }

    private static string? Read(string text, string id) => LaunchOptionCatalog.Find(id)!.Read(LaunchOptionsLine.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("%command%")]
    [InlineData("DXVK_HUD=fps PROTON_ENABLE_WAYLAND=1 %command%")]
    [InlineData("gamemoderun mangohud %command% -windowed")]
    [InlineData("strangle 60 gamescope -W 1920 -H 1080 -f --some-flag -- gamemoderun %command%")]
    [InlineData("WINEDLLOVERRIDES=d3d9=n,b %command% 'two words'")]
    public void Parsing_and_writing_back_keeps_the_line(string text)
    {
        var line = LaunchOptionsLine.Parse(text);
        Assert.Equal(text == "%command%" ? string.Empty : text, line.ToString());
    }

    [Fact]
    public void Options_a_proton_build_ignores_are_found_in_its_script_and_wineserver()
    {
        var root = Directory.CreateTempSubdirectory("vintner-proton-").FullName;
        try
        {
            var proton = Path.Combine(root, "proton");
            var runner = new Vintner.Core.Runners.Runner
            {
                Id = "proton:custom:x",
                Type = Vintner.Core.Runners.RunnerType.Proton,
                Origin = Vintner.Core.Runners.RunnerOrigin.Custom,
                Family = "x",
                WineServer = Path.Combine(root, "files", "bin", "wineserver"),
                DisplayName = "x",
                Version = "1",
                Path = root,
                Executable = proton,
            };
            Assert.Empty(ProtonOptionSupport.Ignored(runner)); // unreadable: nothing is claimed

            File.WriteAllText(proton, "\"PROTON_ENABLE_WAYLAND\" \"PROTON_USE_WINED3D\" \"PROTON_NO_FSYNC\" \"PROTON_NO_ESYNC\"");
            Assert.Equal(["proton-hdr", "proton-no-ntsync"], ProtonOptionSupport.Ignored(runner).Order());

            Directory.CreateDirectory(Path.Combine(root, "files", "bin"));
            File.WriteAllText(Path.Combine(root, "files", "bin", "wineserver"), "\0PROTON_NO_NTSYNC\0");
            Assert.Equal(["proton-hdr"], ProtonOptionSupport.Ignored(runner));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_line_without_the_placeholder_is_game_arguments_as_in_steam()
    {
        var line = LaunchOptionsLine.Parse("-windowed -lang ja");
        Assert.Equal(["-windowed", "-lang", "ja"], line.Arguments);
        Assert.Empty(line.Environment);
        Assert.Equal("%command% -windowed -lang ja", line.ToString());
    }

    [Fact]
    public void Switches_add_and_remove_their_part_and_keep_everything_else()
    {
        var text = Toggle("FOO=bar prime-run %command% -fast", "proton-wayland", LaunchOption.On);
        Assert.Equal("FOO=bar PROTON_ENABLE_WAYLAND=1 prime-run %command% -fast", text);
        Assert.Equal(LaunchOption.On, Read(text, "proton-wayland"));

        text = Toggle(text, "gamemode", LaunchOption.On);
        text = Toggle(text, "mangohud", LaunchOption.On);
        Assert.Equal("FOO=bar PROTON_ENABLE_WAYLAND=1 gamemoderun mangohud prime-run %command% -fast", text);

        text = Toggle(text, "proton-wayland", null);
        text = Toggle(text, "gamemode", null);
        Assert.Equal("FOO=bar mangohud prime-run %command% -fast", text);
        Assert.Null(Read(text, "gamemode"));
    }

    [Fact]
    public void Gamescope_settings_are_written_before_the_separator_and_wrap_the_other_wrappers()
    {
        var text = Toggle("gamemoderun %command%", "gamescope", LaunchOption.On);
        Assert.Equal("gamescope -- gamemoderun %command%", text);

        text = Toggle(text, "gamescope-game", "1280x720");
        text = Toggle(text, "gamescope-output", "2560x1440");
        text = Toggle(text, "gamescope-fullscreen", LaunchOption.On);
        text = Toggle(text, "gamescope-scaler", "fit");
        Assert.Equal("gamescope -w 1280 -h 720 -W 2560 -H 1440 -f -S fit -- gamemoderun %command%", text);
        Assert.Equal("1280x720", Read(text, "gamescope-game"));
        Assert.Equal("2560x1440", Read(text, "gamescope-output"));

        // Changing a value keeps its place; clearing removes both words.
        text = Toggle(text, "gamescope-game", "1920x1080");
        text = Toggle(text, "gamescope-output", null);
        Assert.Equal("gamescope -w 1920 -h 1080 -f -S fit -- gamemoderun %command%", text);

        Assert.Equal("gamemoderun %command%", Toggle(text, "gamescope", null));
    }

    [Theory]
    [InlineData("gamescope --output-width 1920 --output-height=1080 -- %command%", "gamescope-output", "1920x1080")]
    [InlineData("/usr/bin/gamescope --fullscreen -- %command%", "gamescope-fullscreen", LaunchOption.On)]
    [InlineData("gamescope --scaler=integer -- %command%", "gamescope-scaler", "integer")]
    [InlineData("gamescope -r 60 -- %command%", "gamescope-fps", "60")]
    [InlineData("DXVK_HUD=fps,frametimes %command%", "dxvk-hud", "fps,frametimes")]
    [InlineData("DXVK_HUD=0 %command%", "dxvk-hud", null)]
    [InlineData("PROTON_NO_NTSYNC=0 %command%", "proton-no-ntsync", null)]
    [InlineData("gamemoderun %command%", "gamescope-fullscreen", null)]
    public void Options_are_read_in_their_other_spellings(string text, string id, string? expected) =>
        Assert.Equal(expected, Read(text, id));

    [Fact]
    public void Long_spellings_are_replaced_by_the_short_one_where_they_were()
    {
        var text = Toggle("gamescope --output-width=1920 -f --output-height 1080 -- %command%", "gamescope-output", "1280x800");
        Assert.Equal("gamescope -W 1280 -f -H 800 -- %command%", text);
    }

    [Fact]
    public void Nvidia_prime_sets_and_clears_its_three_variables()
    {
        var text = Toggle("%command%", "nvidia-prime", LaunchOption.On);
        Assert.Equal("__NV_PRIME_RENDER_OFFLOAD=1 __VK_LAYER_NV_optimus=NVIDIA_only __GLX_VENDOR_LIBRARY_NAME=nvidia %command%", text);
        Assert.Equal(string.Empty, Toggle(text, "nvidia-prime", null));
    }

    [Fact]
    public void Values_with_spaces_are_quoted()
    {
        var line = LaunchOptionsLine.Parse("%command%");
        line.SetEnvironment("WINEDLLOVERRIDES", "d3d9=n b");
        Assert.Equal("'WINEDLLOVERRIDES=d3d9=n b' %command%", line.ToString());
        Assert.Equal("d3d9=n b", CommandTemplate.Parse(line.ToString()).Environment["WINEDLLOVERRIDES"]);
    }

    [Fact]
    public void Unbalanced_quotes_are_reported()
    {
        Assert.Throws<FormatException>(() => LaunchOptionsLine.Parse("FOO='bar %command%"));
    }

    [Fact]
    public void Every_option_has_a_syntax_and_switches_round_trip()
    {
        foreach (var option in LaunchOptionCatalog.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(option.Syntax), option.Id);
            if (option.Kind != LaunchOptionKind.Switch)
            {
                continue;
            }

            var line = LaunchOptionsLine.Parse("gamescope -- %command%");
            option.Write(line, LaunchOption.On);
            Assert.Equal(LaunchOption.On, option.Read(LaunchOptionsLine.Parse(line.ToString())));
            option.Write(line, null);
            Assert.Null(option.Read(LaunchOptionsLine.Parse(line.ToString())));
        }
    }

    [Fact]
    public void Wrappers_written_into_the_template_are_checked_before_the_launch()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Wrappers are Linux-only (POSIX paths).");
        var game = new Game
        {
            Title = "G",
            Kind = GameKind.Native,
            InstallDirectory = "/games/g",
            Settings = new LaunchSettings { CommandTemplate = "PROTON_ENABLE_WAYLAND=1 gamescope -f -- gamemoderun %command%" },
        };
        var profile = new LaunchProfile { GameId = game.Id, Executable = "run.sh", IsDefault = true };

        var plan = LaunchPlanBuilder.Build(game, profile, null, false, _ => true, _ => true, null, name => "/usr/bin/" + name);
        Assert.Equal(["gamescope", "-f", "--", "gamemoderun", "/games/g/run.sh"], plan.Command);
        Assert.Equal("1", plan.EnvironmentSet["PROTON_ENABLE_WAYLAND"]);

        var ex = Assert.Throws<LaunchException>(() =>
            LaunchPlanBuilder.Build(game, profile, null, false, _ => true, _ => true, null, name => name == "gamescope" ? null : "/usr/bin/" + name));
        Assert.Equal(LaunchError.WrapperNotFound, ex.Error);
        Assert.Equal("gamescope", ex.UserMessage!.Arguments!["program"]);
    }
}
