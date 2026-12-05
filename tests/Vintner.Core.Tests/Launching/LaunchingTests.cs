using Vintner.Core.Games;
using Vintner.Core.Launching;

namespace Vintner.Core.Tests.Launching;

public class ShellWordsTests
{
    [Theory]
    [InlineData("", new string[0])]
    [InlineData("  a  b\tc ", new[] { "a", "b", "c" })]
    [InlineData("'a b' \"c d\"", new[] { "a b", "c d" })]
    [InlineData("a\\ b", new[] { "a b" })]
    [InlineData("\"say \\\"hi\\\"\"", new[] { "say \"hi\"" })]
    [InlineData("'it'\\''s'", new[] { "it's" })]
    [InlineData("\"$HOME\" '$X'", new[] { "$HOME", "$X" })] // no expansion
    [InlineData("pre\"mid dle\"post", new[] { "premid dlepost" })]
    [InlineData("\"\" ''", new[] { "", "" })]
    [InlineData("\"C:\\Games\\x.exe\"", new[] { "C:\\Games\\x.exe" })]
    public void Split_follows_posix_quoting_without_expansion(string input, string[] expected)
    {
        Assert.Equal(expected, ShellWords.Split(input));
    }

    [Theory]
    [InlineData("'open")]
    [InlineData("\"open")]
    public void Split_rejects_unterminated_quotes(string input)
    {
        Assert.Throws<FormatException>(() => ShellWords.Split(input));
    }

    [Fact]
    public void Join_round_trips_through_split()
    {
        string[] words = ["plain", "with space", "it's", "", "a\"b"];

        Assert.Equal(words, ShellWords.Split(ShellWords.Join(words)));
    }
}

public class CommandTemplateTests
{
    [Fact]
    public void Parses_steam_style_options()
    {
        var t = CommandTemplate.Parse("DXVK_HUD=1 PROTON_LOG=1 gamemoderun mangohud %command% -windowed -lang ja");

        Assert.Equal(new Dictionary<string, string> { ["DXVK_HUD"] = "1", ["PROTON_LOG"] = "1" }, t.Environment);
        Assert.Equal(["gamemoderun", "mangohud"], t.Prefix);
        Assert.Equal(["-windowed", "-lang", "ja"], t.Suffix);
        Assert.Equal(["gamemoderun", "mangohud", "game", "-x", "-windowed", "-lang", "ja"], t.Apply(["game", "-x"]));
    }

    [Fact]
    public void Without_placeholder_everything_is_appended()
    {
        var t = CommandTemplate.Parse("-novid -console");

        Assert.Empty(t.Environment);
        Assert.Empty(t.Prefix);
        Assert.Equal(["game", "-novid", "-console"], t.Apply(["game"]));
    }

    [Fact]
    public void Assignments_after_a_wrapper_are_arguments_not_environment()
    {
        var t = CommandTemplate.Parse("A=1 env B=2 %command%");

        Assert.Equal(["A"], t.Environment.Keys);
        Assert.Equal(["env", "B=2"], t.Prefix);
    }

    [Fact]
    public void Quoted_values_are_supported()
    {
        var t = CommandTemplate.Parse("WINEDLLOVERRIDES=\"d3d9=n,b\" gamescope -W 1920 -- %command%");

        Assert.Equal("d3d9=n,b", t.Environment["WINEDLLOVERRIDES"]);
        Assert.Equal(["gamescope", "-W", "1920", "--"], t.Prefix);
    }
}

public class LaunchSettingsResolverTests
{
    [Fact]
    public void Inner_layers_override_and_record_sources()
    {
        var result = LaunchSettingsResolver.Resolve(
        [
            (LaunchLayer.Global, new LaunchSettings { WorkingDirectory = "g", Environment = new() { ["A"] = "global", ["B"] = "global" }, ExtraArguments = "-g" }),
            (LaunchLayer.Game, null),
            (LaunchLayer.Profile, new LaunchSettings { Environment = new() { ["A"] = "profile" }, ExtraArguments = "-p", CommandTemplate = "x %command%" }),
        ]);

        Assert.Equal("g", result.WorkingDirectory);
        Assert.Equal("profile", result.EnvironmentSet["A"]);
        Assert.Equal("global", result.EnvironmentSet["B"]);
        Assert.Equal(["-g", "-p"], result.ExtraArguments);
        Assert.Equal("x %command%", result.CommandTemplate);
        Assert.Equal(LaunchLayer.Global, result.Sources[LaunchSettingsResolver.WorkingDirectoryKey]);
        Assert.Equal(LaunchLayer.Profile, result.Sources["env:A"]);
        Assert.Equal(LaunchLayer.Global, result.Sources["env:B"]);
    }

    [Fact]
    public void Null_value_removes_variable_and_a_later_layer_can_set_it_again()
    {
        var removed = LaunchSettingsResolver.Resolve(
        [
            (LaunchLayer.Global, new LaunchSettings { Environment = new() { ["X"] = "1" } }),
            (LaunchLayer.Game, new LaunchSettings { Environment = new() { ["X"] = null } }),
        ]);
        var reset = LaunchSettingsResolver.Resolve(
        [
            (LaunchLayer.Global, new LaunchSettings { Environment = new() { ["X"] = "1" } }),
            (LaunchLayer.Game, new LaunchSettings { Environment = new() { ["X"] = null } }),
            (LaunchLayer.Profile, new LaunchSettings { Environment = new() { ["X"] = "2" } }),
        ]);

        Assert.False(removed.EnvironmentSet.ContainsKey("X"));
        Assert.Contains("X", removed.EnvironmentRemove);
        Assert.Equal("2", reset.EnvironmentSet["X"]);
        Assert.DoesNotContain("X", reset.EnvironmentRemove);
    }

    [Fact]
    public void Settings_equality_compares_environment_by_value()
    {
        var a = new LaunchSettings { Environment = new() { ["A"] = "1" } };
        var b = new LaunchSettings { Environment = new() { ["A"] = "1" } };

        Assert.Equal(a, b);
        Assert.NotEqual(a, b with { CommandTemplate = "x" });
        Assert.Equal(new LaunchSettings(), new LaunchSettings { Environment = [] });
    }
}

public sealed class LaunchPlanBuilderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vintner-plan-" + Guid.NewGuid().ToString("N"));

    public LaunchPlanBuilderTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "bin"));
        File.WriteAllText(Path.Combine(_dir, "bin", "game"), "#!/bin/sh\n");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private (Game Game, LaunchProfile Profile) NativeGame(string? arguments = null, LaunchSettings? profileSettings = null)
    {
        var game = new Game { Title = "Game", Kind = GameKind.Native, InstallDirectory = _dir };
        var profile = new LaunchProfile { GameId = game.Id, Executable = Path.Combine("bin", "game"), Arguments = arguments, IsDefault = true, Settings = profileSettings ?? new() };
        game.LaunchProfiles.Add(profile);
        return (game, profile);
    }

    private static LaunchPlan Build(Game game, LaunchProfile profile, LaunchSettings? global = null, bool windows = false) =>
        LaunchPlanBuilder.Build(game, profile, global, windows, File.Exists, Directory.Exists);

    [Fact]
    public void Builds_command_with_arguments_template_and_environment()
    {
        var (game, profile) = NativeGame("-a 'b c'", new LaunchSettings { CommandTemplate = "MANGOHUD=1 gamemoderun %command% -z", ExtraArguments = "-p" });
        game.Settings = new LaunchSettings { Environment = new() { ["G"] = "1" } };

        var plan = Build(game, profile, new LaunchSettings { ExtraArguments = "-global" });

        var exe = Path.Combine(_dir, "bin", "game");
        Assert.Equal(["gamemoderun", exe, "-a", "b c", "-global", "-p", "-z"], plan.Command);
        Assert.Equal(Path.Combine(_dir, "bin"), plan.WorkingDirectory);
        Assert.Equal("1", plan.EnvironmentSet["MANGOHUD"]);
        Assert.Equal("1", plan.EnvironmentSet["G"]);
        Assert.Equal(LaunchLayer.Profile, plan.Sources["env:MANGOHUD"]);
    }

    [Fact]
    public void Relative_working_directory_is_resolved_against_install_directory()
    {
        var (game, profile) = NativeGame(profileSettings: new LaunchSettings { WorkingDirectory = "." });

        Assert.Equal(_dir, Build(game, profile).WorkingDirectory);
    }

    [Fact]
    public void Missing_executable_is_a_launch_error()
    {
        var (game, profile) = NativeGame();
        profile.Executable = "missing";

        var ex = Assert.Throws<LaunchException>(() => Build(game, profile));
        Assert.Equal(LaunchError.ExecutableNotFound, ex.Error);
        Assert.Equal("Launch.Error.ExecutableNotFound", ex.UserMessage?.Key);
    }

    [Fact]
    public void Unbalanced_quotes_are_a_launch_error()
    {
        var (game, profile) = NativeGame("'oops");

        Assert.Equal(LaunchError.InvalidArguments, Assert.Throws<LaunchException>(() => Build(game, profile)).Error);
    }

    [Theory]
    [InlineData(GameKind.Translated, LaunchError.RunnerRequired)]
    [InlineData(GameKind.Steam, LaunchError.SteamNotSupportedYet)]
    public void Unsupported_kinds_are_rejected(GameKind kind, LaunchError expected)
    {
        var (game, profile) = NativeGame();
        game.Kind = kind;

        Assert.Equal(expected, Assert.Throws<LaunchException>(() => Build(game, profile)).Error);
    }

    [Fact]
    public void Batch_files_run_through_cmd_on_windows()
    {
        File.WriteAllText(Path.Combine(_dir, "start.bat"), "@echo off");
        var (game, profile) = NativeGame();
        profile.Executable = "start.bat";

        var plan = Build(game, profile, windows: true);

        Assert.Equal(["cmd.exe", "/c", Path.Combine(_dir, "start.bat")], plan.Command);
    }
}
