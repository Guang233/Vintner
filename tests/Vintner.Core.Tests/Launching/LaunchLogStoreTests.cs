using Microsoft.Extensions.Time.Testing;
using Vintner.Core.Launching;
using Vintner.Core.Platform;

namespace Vintner.Core.Tests.Launching;

public sealed class LaunchLogStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("vintner-logs-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void A_log_is_dated_by_the_start_of_the_launch_not_by_its_file()
    {
        var time = new FakeTimeProvider();
        time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("t", TimeSpan.FromHours(8), "t", "t"));
        var store = new LaunchLogStore(new AppPaths(_dir, _dir, _dir, _dir), time);
        var game = Guid.NewGuid();
        var directory = Directory.CreateDirectory(store.DirectoryFor(game)).FullName;
        File.WriteAllText(Path.Combine(directory, "20260301-203005.log"), "");
        File.WriteAllText(Path.Combine(directory, "20260301-203005-120.log"), "");
        File.WriteAllText(Path.Combine(directory, "notes.log"), "");

        var logs = store.List(game).ToDictionary(l => Path.GetFileName(l.Path), l => l.CreatedAt);

        var start = new DateTimeOffset(2026, 3, 1, 20, 30, 5, TimeSpan.FromHours(8));
        Assert.Equal(start, logs["20260301-203005.log"]);
        Assert.Equal(start, logs["20260301-203005-120.log"]);
        Assert.True(logs["notes.log"] > start); // any other name: the file's own time
    }
}
