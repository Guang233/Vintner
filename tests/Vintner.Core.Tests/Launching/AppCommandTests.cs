using Vintner.Core.Games;
using Vintner.Core.Platform;

namespace Vintner.Core.Tests.Launching;

public class AppCommandTests
{
    [Fact]
    public void Parses_the_command_line()
    {
        Assert.Equal(new AppCommand(AppCommandKind.Show), AppCommand.Parse([]));
        Assert.Equal(new AppCommand(AppCommandKind.Show, null, true), AppCommand.Parse(["--minimized"]));
        Assert.Equal(new AppCommand(AppCommandKind.Launch, "Hollow Knight"), AppCommand.Parse(["launch", "Hollow", "Knight"]));
        Assert.Equal(new AppCommand(AppCommandKind.Open, "サクラノ詩"), AppCommand.Parse(["open", "サクラノ詩"]));
        Assert.Equal(new AppCommand(AppCommandKind.Launch, "x", true), AppCommand.Parse(["RUN", "x", "-m"]));
        Assert.Equal(new AppCommand(AppCommandKind.Show), AppCommand.Parse(["launch"]));
    }

    [Theory]
    [InlineData(AppCommandKind.Launch, "サクラノ詩 \t x", false)]
    [InlineData(AppCommandKind.Show, null, true)]
    public void Round_trips_over_the_channel(AppCommandKind kind, string? game, bool minimized)
    {
        var command = new AppCommand(kind, game, minimized);
        Assert.Equal(command, AppCommand.Deserialize(command.Serialize()));
        Assert.Null(AppCommand.Deserialize("garbage"));
        Assert.Null(AppCommand.Deserialize(null));
    }

    [Fact]
    public void Finds_games_by_id_or_title()
    {
        var hollow = new Game { Title = "Hollow Knight" };
        var sakura = new Game { Title = "サクラノ詩", OriginalTitle = "Sakura no Uta" };
        Game[] games = [hollow, sakura];

        Assert.Same(hollow, AppCommand.FindGame(games, hollow.Id.ToString()));
        Assert.Same(hollow, AppCommand.FindGame(games, "hollow-knight"));
        Assert.Same(sakura, AppCommand.FindGame(games, "サクラノ詩"));
        Assert.Same(sakura, AppCommand.FindGame(games, "sakura no uta"));
        Assert.Null(AppCommand.FindGame(games, Guid.NewGuid().ToString()));
        Assert.Null(AppCommand.FindGame(games, "Celeste"));
    }
}
