using System.Globalization;

namespace Vintner.Core.Diagnostics;

/// <summary>
/// The size of the display in real pixels. A desktop with scaling reports a smaller size to programs
/// under XWayland, and a picture made for that size would be blurred again.
/// </summary>
public static class DisplaySize
{
    /// <param name="reported">What the desktop reports for the screen; null when unknown.</param>
    /// <param name="root">Where the kernel lists the displays.</param>
    public static (int Width, int Height)? Native((int Width, int Height)? reported, string root = "/sys/class/drm")
    {
        var displays = Connected(root).Distinct().ToList();
        if (reported is not var (width, height) || width <= 0 || height <= 0)
        {
            return displays.Count == 1 ? displays[0] : null;
        }

        // With several displays, the one of the same shape that is not smaller; a turned display lists its size unturned.
        var portrait = height > width;
        var matching = displays
            .Select(d => portrait ? (Width: d.Height, Height: d.Width) : d)
            .Where(d => d.Width >= width && Math.Abs(((double)d.Width / d.Height) - ((double)width / height)) < 0.02)
            .ToList();
        return matching.Count == 1 ? matching[0] : (width, height);
    }

    private static IEnumerable<(int Width, int Height)> Connected(string root)
    {
        string[] connectors;
        try
        {
            connectors = Directory.Exists(root) ? Directory.GetDirectories(root) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (var connector in connectors)
        {
            // The first mode is the display's own.
            if (Read(connector, "enabled") == "enabled" && Read(connector, "modes") is { } mode && mode.Split('x') is [var w, var h]
                && int.TryParse(w, NumberStyles.None, CultureInfo.InvariantCulture, out var width)
                && int.TryParse(h, NumberStyles.None, CultureInfo.InvariantCulture, out var height) && width > 0 && height > 0)
            {
                yield return (width, height);
            }
        }
    }

    private static string? Read(string connector, string name)
    {
        try
        {
            return File.ReadLines(Path.Combine(connector, name)).FirstOrDefault()?.Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
