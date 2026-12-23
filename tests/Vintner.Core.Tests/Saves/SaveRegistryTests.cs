using Vintner.Core.Saves;

namespace Vintner.Core.Tests.Saves;

public sealed class SaveRegistryTests : IDisposable
{
    private const string Registry = """
        WINE REGISTRY Version 2
        ;; All keys relative to REGISTRY\\User\\S-1-5-21-0-0-0-1000

        #arch=win64

        [Software\\Brand\\\x30b5\x30af\x30e9 \[HD\]] 1700000000
        #time=1dd8a449e6ac920
        @="C:\\game\\"
        "count"=dword:0000002a
        "data"=hex:01,02,\
          03,04
        "name"="\x685c \"x\""
        "raw"="a\nb\1c"
        "path"=str(2):"%HOME%\\x"
        "list"=str(7):"a\0b\0"

        [Software\\Brand\\\x30b5\x30af\x30e9 \[HD\]\\Slot1] 1700000000
        "x"=dword:00000001

        [Software\\Brand\\Untouched] 1700000000
        "save"=dword:00000001

        [Software\\Intel\\Sound\\2.0] 1797909556
        "x"=dword:00000001

        [Software\\Microsoft\\Windows] 1797909556
        "x"=dword:00000001

        """;

    private const string Title = @"Software\Brand\サクラ [HD]";
    private readonly string _file = Path.GetTempFileName();

    public SaveRegistryTests() => File.WriteAllText(_file, Registry);

    public void Dispose() => File.Delete(_file);

    [Fact]
    public void Keys_written_while_the_game_ran_are_found_without_those_of_the_system()
    {
        var written = DateTimeOffset.FromFileTime(0x1dd8a449e6ac920);

        Assert.Equal([new SaveCandidate(new SaveLocation(SaveRoot.Registry, Title), Recommended: false)], SaveRegistry.Scan(_file, written.AddSeconds(-1)));
        Assert.Empty(SaveRegistry.Scan(_file, written.AddSeconds(1)));
        Assert.Contains(SaveRegistry.Scan(_file, DateTimeOffset.UnixEpoch), c => c.Location.Path == @"Software\Brand\Untouched" && c.Recommended);
        Assert.Equal([Title, @"Software\Brand\Untouched"], SaveRegistry.Programs(_file).OrderByDescending(p => p, StringComparer.Ordinal));
    }

    [Fact]
    public void The_exported_file_is_what_regedit_reads()
    {
        var text = SaveRegistry.Export(_file, Title)!;

        Assert.Equal(
            string.Join("\r\n",
                "Windows Registry Editor Version 5.00", "",
                @"[HKEY_CURRENT_USER\Software\Brand\サクラ [HD]]",
                @"@=""C:\\game\\""",
                @"""count""=dword:0000002a",
                @"""data""=hex:01,02,03,04",
                @"""name""=""桜 \""x\""""",
                @"""raw""=hex(1):61,00,0a,00,62,00,01,00,63,00,00,00",
                @"""path""=hex(2):25,00,48,00,4f,00,4d,00,45,00,25,00,5c,00,78,00,00,00",
                @"""list""=hex(7):61,00,00,00,62,00,00,00,00,00", "",
                @"[HKEY_CURRENT_USER\Software\Brand\サクラ [HD]\Slot1]",
                @"""x""=dword:00000001", "", ""),
            text);
        Assert.True(SaveRegistry.OnlyTouches(text, Title));
        Assert.False(SaveRegistry.OnlyTouches(text, Title + @"\Slot1"));
        Assert.Equal(8, SaveRegistry.Count(_file, Title));
        Assert.Null(SaveRegistry.Export(_file, @"Software\Brand\Missing"));
    }

    [Theory]
    [InlineData(@"[HKEY_LOCAL_MACHINE\Software\Brand]")]
    [InlineData(@"[-HKEY_CURRENT_USER\Software\Brand]")]
    [InlineData(@"[HKEY_CURRENT_USER\Software\Brand2]")]
    [InlineData(@" [HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run]")]
    [InlineData("\"a\"=\"\n[HKEY_CURRENT_USER\\Software\\Classes]")]
    public void A_file_that_reaches_beyond_its_key_is_refused(string line) =>
        Assert.False(SaveRegistry.OnlyTouches("Windows Registry Editor Version 5.00\r\n[HKEY_CURRENT_USER\\Software\\Brand]\r\n" + line, @"Software\Brand"));

    [Theory]
    [InlineData(@"HKEY_CURRENT_USER\Software\Brand\Title\", @"Software\Brand\Title")]
    [InlineData(@"计算机\HKEY_CURRENT_USER\Software\Brand", @"Software\Brand")]
    [InlineData(@"[hkcu\Software\Brand", @"Software\Brand")]
    [InlineData(@"HKEY_LOCAL_MACHINE\Software\Brand", null)]
    [InlineData(@"Software", null)]
    [InlineData(@"Software\Wine\DllOverrides", null)]
    [InlineData(@"Software\\Microsoft", null)]
    [InlineData(@"Control Panel\Desktop", null)]
    public void Typed_keys_are_cleaned_up_or_refused(string text, string? expected) => Assert.Equal(expected, SaveRegistry.Normalize(text));
}
