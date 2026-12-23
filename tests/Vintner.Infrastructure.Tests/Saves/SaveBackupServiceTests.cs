using System.IO.Compression;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vintner.Core;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Platform;
using Vintner.Core.Prefixes;
using Vintner.Core.Processes;
using Vintner.Core.Saves;
using Vintner.Core.Settings;
using Vintner.Core.Tracking;
using Vintner.Infrastructure.Persistence;

namespace Vintner.Infrastructure.Tests.Saves;

public sealed class SaveBackupServiceTests : IAsyncLifetime
{
    private static readonly SaveLocation SaveFolder = new(SaveRoot.Game, "savedata");

    private readonly TempDirectory _temp = new();
    private ServiceProvider _services = null!;
    private Game _game = null!;
    private readonly FakeRegistry _registry = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SaveBackupService Saves => _services.GetRequiredService<SaveBackupService>();

    private string GameDirectory => Path.Combine(_temp.Path, "game");

    private string Slot(int number) => Path.Combine(GameDirectory, "savedata", $"slot{number}.dat");

    public async ValueTask InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppPaths>(_temp.Paths);
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddVintnerCore();
        services.AddVintnerInfrastructure();
        services.AddSingleton<IGameProcessHost, NoProcesses>();
        services.AddSingleton<IPrefixRegistry>(_registry);
        services.AddSingleton(new Vintner.Core.Steam.SteamEnvironment([Path.Combine(_temp.Path, "Steam")], false, _ => null));
        _services = services.BuildServiceProvider();
        await _services.GetRequiredService<DatabaseInitializer>().InitializeAsync(Ct);
        _game = await AddGameAsync();
        await PutAsync(Slot(1), "one");
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    private async Task<Game> AddGameAsync()
    {
        var executable = Path.Combine(GameDirectory, "game.exe");
        await PutAsync(executable, "MZ");
        return await _services.GetRequiredService<LibraryService>().AddAsync(
            new AddGameRequest { Title = "サクラノ詩", Kind = GameKind.Translated, InstallDirectory = GameDirectory, MainExecutable = executable }, Ct);
    }

    private static async Task PutAsync(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, text, Ct);
    }

    private Task<SaveBackup?> BackupAsync(SaveBackupTrigger trigger = SaveBackupTrigger.Automatic) => Saves.BackupAsync(_game.Id, trigger, Ct);

    [Fact]
    public async Task Playing_finds_the_saves_once_and_backs_them_up_after_they_are_confirmed()
    {
        var found = new List<string>();
        Saves.Found += (_, e) => found.Add(e.Title);
        var start = DateTimeOffset.UtcNow.AddMinutes(-1);

        await Saves.AfterSessionAsync(_game.Id, start, Ct);
        await Saves.AfterSessionAsync(_game.Id, start, Ct);

        Assert.Equal(["サクラノ詩"], found);
        var state = await Saves.GetAsync(_game.Id, Ct);
        var candidate = state.Candidates.Single(c => c.Location == SaveFolder);
        Assert.Equal((1, 3L), (candidate.Files, candidate.Bytes));
        Assert.Empty(state.Backups); // nothing is copied before the user confirmed it

        await Saves.ConfirmAsync(_game.Id, SaveFolder, Ct);
        await Saves.AfterSessionAsync(_game.Id, start, Ct);
        await Saves.AfterSessionAsync(_game.Id, start, Ct); // unchanged

        var backup = Assert.Single((await Saves.GetAsync(_game.Id, Ct)).Backups);
        Assert.Equal((SaveBackupTrigger.Automatic, 1, "サクラノ詩"), (backup.Info.Trigger, backup.Info.Files, backup.Info.Title));
    }

    [Fact]
    public async Task Ignored_places_are_not_offered_again()
    {
        var start = DateTimeOffset.UtcNow.AddMinutes(-1);
        await Saves.AfterSessionAsync(_game.Id, start, Ct);
        await Saves.IgnoreAsync(_game.Id, SaveFolder, Ct);
        await Saves.AfterSessionAsync(_game.Id, start, Ct);

        Assert.DoesNotContain((await Saves.GetAsync(_game.Id, Ct)).Candidates, c => c.Location == SaveFolder);
    }

    [Fact]
    public async Task Restoring_backs_up_the_current_saves_first_and_keeps_newer_files()
    {
        await Saves.ConfirmAsync(_game.Id, SaveFolder, Ct);
        var backup = (await BackupAsync())!;
        await PutAsync(Slot(1), "changed");
        await PutAsync(Slot(2), "newer");

        var result = await Saves.RestoreAsync(_game.Id, backup, Ct);

        Assert.Equal(new SaveRestoreResult(1, 0), result);
        Assert.Equal("one", await File.ReadAllTextAsync(Slot(1), Ct));
        Assert.Equal("newer", await File.ReadAllTextAsync(Slot(2), Ct));
        var backups = (await Saves.GetAsync(_game.Id, Ct)).Backups;
        Assert.Equal([SaveBackupTrigger.BeforeRestore, SaveBackupTrigger.Automatic], backups.Select(b => b.Info.Trigger));

        // The restore can be undone.
        await Saves.RestoreAsync(_game.Id, backups[0], Ct);
        Assert.Equal("changed", await File.ReadAllTextAsync(Slot(1), Ct));
        Assert.Equal(["slot1.dat", "slot2.dat"], Directory.GetFiles(Path.Combine(GameDirectory, "savedata")).Select(Path.GetFileName).Order());
    }

    [Fact]
    public async Task A_damaged_backup_changes_nothing()
    {
        await Saves.ConfirmAsync(_game.Id, SaveFolder, Ct);
        await PutAsync(Slot(1), new string('a', 5000) + Guid.NewGuid());
        var backup = (await BackupAsync())!;
        var bytes = await File.ReadAllBytesAsync(backup.Path, Ct);
        bytes[60] ^= 0xFF; // in the compressed data of the first file
        await File.WriteAllBytesAsync(backup.Path, bytes, Ct);
        await PutAsync(Slot(1), "current");

        await Assert.ThrowsAsync<SaveException>(() => Saves.RestoreAsync(_game.Id, backup, Ct));

        Assert.Equal("current", await File.ReadAllTextAsync(Slot(1), Ct));
        Assert.Empty(Directory.GetDirectories(Saves.DirectoryOf(_game.Id)));
    }

    [Fact]
    public async Task Only_automatic_backups_are_pruned_and_missing_saves_make_none()
    {
        await _services.GetRequiredService<ISettingsService>().UpdateAsync(s => s with { Saves = s.Saves with { KeepAutomatic = 2 } }, Ct);
        await Saves.ConfirmAsync(_game.Id, SaveFolder, Ct);
        await BackupAsync(SaveBackupTrigger.Manual);
        for (var i = 0; i < 4; i++)
        {
            await PutAsync(Slot(1), "state " + i);
            Assert.NotNull(await BackupAsync());
        }

        var triggers = (await Saves.GetAsync(_game.Id, Ct)).Backups.Select(b => b.Info.Trigger);
        Assert.Equal([SaveBackupTrigger.Automatic, SaveBackupTrigger.Automatic, SaveBackupTrigger.Manual], triggers);

        Directory.Delete(Path.Combine(GameDirectory, "savedata"), recursive: true);
        Assert.Null(await BackupAsync());
        Assert.Equal(3, (await Saves.GetAsync(_game.Id, Ct)).Backups.Count);
    }

    [Fact]
    public async Task Saves_in_the_prefix_come_back_in_a_new_prefix_of_a_game_added_again()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Prefixes are Linux-only.");
        var first = await AddPrefixAsync(_game, "first");
        await PutAsync(Path.Combine(first, "drive_c", "users", "steamuser", "AppData", "Roaming", "Brand", "a.sav"), "prefix save");
        await Saves.AddFolderAsync(_game.Id, Path.Combine(first, "drive_c", "users", "steamuser", "AppData", "Roaming", "Brand"), Ct);
        Assert.Equal(new SaveLocation(SaveRoot.User, "AppData/Roaming/Brand"), Assert.Single((await Saves.GetAsync(_game.Id, Ct)).Locations).Location);
        var backup = (await BackupAsync())!;

        // Removing the game keeps its backups; the new entry imports one.
        await _services.GetRequiredService<LibraryService>().DeleteAsync(_game.Id, deleteFiles: false, Ct);
        Assert.True(File.Exists(backup.Path));
        var again = await AddGameAsync();
        await Saves.ImportAsync(again.Id, backup.Path, Ct);
        var imported = Assert.Single((await Saves.GetAsync(again.Id, Ct)).Backups);
        Assert.Equal(SaveBackupTrigger.Imported, imported.Info.Trigger);
        Assert.Equal("Saves.Error.NoPrefix", (await Assert.ThrowsAsync<SaveException>(() => Saves.RestoreAsync(again.Id, imported, Ct))).UserMessage!.Key);

        var second = await AddPrefixAsync(again, "second");
        await Saves.RestoreAsync(again.Id, imported, Ct);
        Assert.Equal("prefix save", await File.ReadAllTextAsync(Path.Combine(second, "drive_c", "users", "steamuser", "AppData", "Roaming", "Brand", "a.sav"), Ct));
    }

    [Fact]
    public async Task A_backup_cannot_write_outside_the_confirmed_locations()
    {
        await Saves.ConfirmAsync(_game.Id, SaveFolder, Ct);
        var archive = Path.Combine(_temp.Path, "foreign.zip");
        await using (var zip = await ZipFile.OpenAsync(archive, ZipArchiveMode.Create, Ct))
        {
            void Add(string name, string text)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }

            Add("backup.json", $$"""{"title":"x","locations":[{"root":"game","path":"savedata"},{"root":"absolute","path":"{{_temp.Path.Replace('\\', '/')}}"}]}""");
            Add("files/0/slot1.dat", "good");
            Add("files/0/../game.exe", "evil");
            Add("files/1/evil.txt", "evil");
            Add("files/7/evil.txt", "evil");
        }

        await Saves.ImportAsync(_game.Id, archive, Ct);
        var result = await Saves.RestoreAsync(_game.Id, Assert.Single((await Saves.GetAsync(_game.Id, Ct)).Backups), Ct);

        Assert.Equal(new SaveRestoreResult(1, 3), result);
        Assert.Equal("good", await File.ReadAllTextAsync(Slot(1), Ct));
        Assert.Equal("MZ", await File.ReadAllTextAsync(Path.Combine(GameDirectory, "game.exe"), Ct));
        Assert.False(File.Exists(Path.Combine(_temp.Path, "evil.txt")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("savedata/..")]
    public async Task An_imported_backup_cannot_claim_the_whole_game_directory(string path)
    {
        var archive = Path.Combine(_temp.Path, "whole.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            await using (var info = new StreamWriter(zip.CreateEntry("backup.json").Open()))
            {
                await info.WriteAsync(System.Text.Json.JsonSerializer.Serialize(
                    new { title = "x", createdAt = DateTimeOffset.UtcNow, trigger = "manual", files = 1, fingerprint = "f", locations = new[] { new { root = "game", path } } }));
            }

            await using var file = new StreamWriter(zip.CreateEntry("files/0/game.exe").Open());
            await file.WriteAsync("evil");
        }

        await Saves.ImportAsync(_game.Id, archive, Ct);
        var state = await Saves.GetAsync(_game.Id, Ct);
        Assert.Empty(state.Locations);
        Assert.Equal(new SaveRestoreResult(0, 1), await Saves.RestoreAsync(_game.Id, Assert.Single(state.Backups), Ct));
        Assert.Equal("MZ", await File.ReadAllTextAsync(Path.Combine(GameDirectory, "game.exe"), Ct));
    }

    [Fact]
    public async Task Folders_that_hold_more_than_saves_are_refused()
    {
        foreach (var folder in new[] { GameDirectory, _temp.Path, Path.GetPathRoot(_temp.Path)! })
        {
            await Assert.ThrowsAsync<SaveException>(() => Saves.AddFolderAsync(_game.Id, folder, Ct));
        }

        await PutAsync(Path.Combine(_temp.Path, "text.zip"), "no archive");
        await Assert.ThrowsAsync<SaveException>(() => Saves.ImportAsync(_game.Id, Path.Combine(_temp.Path, "text.zip"), Ct));
    }

    private static string UserReg(string progress, long time) =>
        $"""
        WINE REGISTRY Version 2

        [Software\\Brand\\Title] {time}
        "progress"="{progress}"

        """;

    [Fact]
    public async Task Saves_in_the_registry_are_found_backed_up_and_written_back_through_wine()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Prefixes are Linux-only.");
        var file = Path.Combine(await AddPrefixAsync(_game, "p"), "user.reg");
        var key = new SaveLocation(SaveRoot.Registry, @"Software\Brand\Title");
        var start = DateTimeOffset.UtcNow.AddMinutes(-1);
        await PutAsync(file, UserReg("old", start.ToUnixTimeSeconds() - 60));
        await Saves.AfterSessionAsync(_game.Id, start, Ct);
        Assert.DoesNotContain((await Saves.GetAsync(_game.Id, Ct)).Candidates, c => c.Location == key);

        // Wine writes the file when it is asked to finish.
        _registry.OnFlush = () => File.WriteAllText(file, UserReg("one", DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        await Saves.AfterSessionAsync(_game.Id, start, Ct);
        _registry.OnFlush = null;
        var found = (await Saves.GetAsync(_game.Id, Ct)).Candidates.Single(c => c.Location == key);
        Assert.Equal((1, true), (found.Files, found.Recommended));

        await Saves.ConfirmAsync(_game.Id, key, Ct);
        var backup = (await BackupAsync())!;
        await PutAsync(file, UserReg("one", DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 100));
        Assert.Null(await BackupAsync()); // only written again
        await PutAsync(file, UserReg("two", DateTimeOffset.UtcNow.ToUnixTimeSeconds()));

        Assert.Equal(new SaveRestoreResult(1, 0), await Saves.RestoreAsync(_game.Id, backup, Ct));

        Assert.Contains("[HKEY_CURRENT_USER\\Software\\Brand\\Title]\r\n\"progress\"=\"one\"\r\n", Assert.Single(_registry.Imported), StringComparison.Ordinal);
        Assert.Equal(2, (await Saves.GetAsync(_game.Id, Ct)).Backups.Count); // the state before is kept
        Assert.DoesNotContain(Directory.GetFileSystemEntries(Saves.DirectoryOf(_game.Id)), e => Path.GetFileName(e).StartsWith('.'));
    }

    [Fact]
    public async Task Registry_keys_are_added_by_hand_only_when_they_are_a_games()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Prefixes are Linux-only.");
        Assert.Equal("Saves.Error.NoPrefix", (await Assert.ThrowsAsync<SaveException>(() => Saves.AddRegistryKeyAsync(_game.Id, @"Software\Brand", Ct))).UserMessage!.Key);
        await PutAsync(Path.Combine(await AddPrefixAsync(_game, "p"), "user.reg"), UserReg("one", 1));

        Assert.Equal([@"Software\Brand\Title"], await Saves.RegistryKeysAsync(_game.Id, Ct));
        Assert.Equal("Saves.Error.RegistryKey", (await Assert.ThrowsAsync<SaveException>(() => Saves.AddRegistryKeyAsync(_game.Id, @"HKCU\Software\Microsoft\Windows", Ct))).UserMessage!.Key);
        Assert.Equal("Saves.Error.RegistryKeyMissing", (await Assert.ThrowsAsync<SaveException>(() => Saves.AddRegistryKeyAsync(_game.Id, @"HKCU\Software\Other", Ct))).UserMessage!.Key);
        await Saves.AddRegistryKeyAsync(_game.Id, @"HKEY_CURRENT_USER\Software\Brand\Title\", Ct);
        Assert.Equal(new SaveLocation(SaveRoot.Registry, @"Software\Brand\Title"), Assert.Single((await Saves.GetAsync(_game.Id, Ct)).Locations).Location);
    }

    [Theory]
    [InlineData(@"Software\Brand", @"Software\Brand\Title", 1)]
    [InlineData(@"Software\Brand", @"Software\Microsoft\Windows\CurrentVersion\Run", 0)]
    [InlineData(@"Software\Microsoft\Windows", @"Software\Microsoft\Windows\CurrentVersion\Run", 0)]
    public async Task An_imported_backup_only_writes_the_registry_keys_it_names(string location, string written, int imported)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Prefixes are Linux-only.");
        await PutAsync(Path.Combine(await AddPrefixAsync(_game, "p"), "user.reg"), UserReg("one", 1));
        var archive = Path.Combine(_temp.Path, "registry.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            await using (var info = new StreamWriter(zip.CreateEntry("backup.json").Open()))
            {
                await info.WriteAsync(System.Text.Json.JsonSerializer.Serialize(
                    new { title = "x", createdAt = DateTimeOffset.UtcNow, trigger = "manual", files = 1, fingerprint = "f", locations = new[] { new { root = "registry", path = location } } }));
            }

            await using var file = new StreamWriter(zip.CreateEntry("files/0/registry.reg").Open());
            await file.WriteAsync($"Windows Registry Editor Version 5.00\r\n\r\n[HKEY_CURRENT_USER\\{written}]\r\n\"a\"=\"b\"\r\n");
        }

        await Saves.ImportAsync(_game.Id, archive, Ct);
        var result = await Saves.RestoreAsync(_game.Id, Assert.Single((await Saves.GetAsync(_game.Id, Ct)).Backups), Ct);

        Assert.Equal(new SaveRestoreResult(imported, 1 - imported), result);
        Assert.Equal(imported, _registry.Imported.Count);
    }

    private sealed class FakeRegistry : IPrefixRegistry
    {
        public List<string> Imported { get; } = [];

        public Action? OnFlush { get; set; }

        public Task FlushAsync(Prefix prefix, CancellationToken cancellationToken = default)
        {
            OnFlush?.Invoke();
            return Task.CompletedTask;
        }

        public async Task ImportAsync(Prefix prefix, string file, CancellationToken cancellationToken = default) =>
            Imported.Add(await File.ReadAllTextAsync(file, cancellationToken));
    }

    private async Task<string> AddPrefixAsync(Game game, string name)
    {
        var path = Path.Combine(_temp.Path, "prefixes", name);
        Directory.CreateDirectory(Path.Combine(path, "drive_c", "users", "steamuser"));
        var prefix = new Prefix { Name = name, Path = path };
        await _services.GetRequiredService<IPrefixRepository>().AddAsync(prefix, Ct);
        var library = _services.GetRequiredService<LibraryService>();
        var stored = (await library.GetAsync(game.Id, Ct))!;
        stored.PrefixId = prefix.Id;
        await library.UpdateAsync(stored, Ct);
        return path;
    }

    private sealed class NoProcesses : IGameProcessHost
    {
        public Task<IGameProcess> StartAsync(GameProcessStartInfo startInfo, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IGameProcess?> TryReattachAsync(Guid sessionId, string? trackingMethod, string? installDirectory, CancellationToken cancellationToken = default) =>
            Task.FromResult<IGameProcess?>(null);
    }
}
