using System.Security.Cryptography;
using System.Text;

namespace Vintner.Core.Platform;

public enum AppCommandKind
{
    /// <summary>Show the main window.</summary>
    Show,

    /// <summary>Launch a game.</summary>
    Launch,

    /// <summary>Open a game's detail page.</summary>
    Open,
}

/// <summary>
/// A command-line request (docs/modules/01-library.md §5.1): <c>vintner</c>,
/// <c>vintner launch &lt;game&gt;</c>, <c>vintner open &lt;game&gt;</c>, <c>--minimized</c>.
/// A game is its id or its title.
/// </summary>
public sealed record AppCommand(AppCommandKind Kind, string? Game = null, bool Minimized = false)
{
    /// <summary>Starts with the window minimized.</summary>
    public const string MinimizedOption = "--minimized";

    public static AppCommand Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var minimized = args.Any(a => a is MinimizedOption or "-m");
        var rest = args.Where(a => !a.StartsWith('-')).ToList();
        if (rest.Count >= 2 && rest[0].ToLowerInvariant() is "launch" or "run" or "open")
        {
            var game = string.Join(' ', rest.Skip(1));
            return new AppCommand(rest[0].Equals("open", StringComparison.OrdinalIgnoreCase) ? AppCommandKind.Open : AppCommandKind.Launch, game, minimized);
        }

        return new AppCommand(AppCommandKind.Show, null, minimized);
    }

    /// <summary>One line of text for the single-instance channel.</summary>
    public string Serialize() => $"{Kind}\t{(Minimized ? 1 : 0)}\t{Game}";

    public static AppCommand? Deserialize(string? line)
    {
        var parts = line?.Split('\t', 3);
        if (parts is not { Length: 3 } || !Enum.TryParse<AppCommandKind>(parts[0], out var kind))
        {
            return null;
        }

        return new AppCommand(kind, parts[2].Length == 0 ? null : parts[2], parts[1] == "1");
    }

    /// <summary>Pipe name shared by instances using the same data directory.</summary>
    public static string ChannelName(IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Environment.UserName + "\n" + paths.DataDirectory));
        return "vintner-" + Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    /// <summary>
    /// Resolves the game: an id, an exact title, or a title ignoring case, spaces and punctuation.
    /// </summary>
    public static Games.Game? FindGame(IEnumerable<Games.Game> games, string reference)
    {
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(reference);
        var list = games.ToList();
        if (Guid.TryParse(reference, out var id))
        {
            return list.FirstOrDefault(g => g.Id == id);
        }

        return list.FirstOrDefault(g => string.Equals(g.Title, reference, StringComparison.Ordinal))
               ?? list.FirstOrDefault(g => Slug(g.Title) == Slug(reference) || (g.OriginalTitle is { } o && Slug(o) == Slug(reference)));
    }

    private static string Slug(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
