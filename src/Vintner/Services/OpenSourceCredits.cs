namespace Vintner.Services;

/// <param name="License">The SPDX name of its license.</param>
public sealed record Credit(string Name, string License, string Url);

/// <summary>What Vintner is built with, for the about page. Keep it in step with <c>Directory.Packages.props</c>.</summary>
public static class OpenSourceCredits
{
    public static IReadOnlyList<Credit> All { get; } =
    [
        new(".NET", "MIT", "https://github.com/dotnet/runtime"),
        new("Avalonia", "MIT", "https://github.com/AvaloniaUI/Avalonia"),
        new("SukiUI", "MIT", "https://github.com/kikipoulet/SukiUI"),
        new("Material Design Icons", "Apache-2.0", "https://github.com/Templarian/MaterialDesign"),
        new("Material.Icons.Avalonia", "MIT", "https://github.com/AvaloniaUtils/Material.Icons.Avalonia"),
        new("Inter", "OFL-1.1", "https://github.com/rsms/inter"),
        new("SkiaSharp", "MIT", "https://github.com/mono/SkiaSharp"),
        new("CommunityToolkit.Mvvm", "MIT", "https://github.com/CommunityToolkit/dotnet"),
        new("Entity Framework Core", "MIT", "https://github.com/dotnet/efcore"),
        new("SQLite", "Public Domain", "https://www.sqlite.org"),
        new("Serilog", "Apache-2.0", "https://github.com/serilog/serilog"),
        new("SharpCompress", "MIT", "https://github.com/adamhathcock/sharpcompress"),
        new("DiscUtils", "MIT", "https://github.com/LTRData/DiscUtils"),
        new("Tmds.DBus", "MIT", "https://github.com/tmds/Tmds.DBus"),
    ];
}
