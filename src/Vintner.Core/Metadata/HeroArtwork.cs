using Vintner.Core.Games;

namespace Vintner.Core.Metadata;

/// <summary>
/// What the detail page shows as its background (docs/modules/06-metadata.md §6.1): the game's
/// own background artwork, or, when no source has one (VNDB and Bangumi never do), one of its
/// screenshots, or else its cover. Only an early, wide screenshot rated safe by its source stands
/// in: later ones may give the story away, and the background is the largest image on the page.
/// </summary>
public static class HeroArtwork
{
    /// <summary>Screenshots looked at: VNDB lists them release by release, the first ones are early in the game.</summary>
    public const int ScreenshotsConsidered = 4;

    /// <summary>Narrower screenshots (portrait phone captures, square crops) fill the wide background badly.</summary>
    private const double MinAspect = 1.25;

    /// <summary>
    /// The background for <paramref name="game"/>, or null. A background the user removed
    /// (locked and empty) stays removed: no screenshot or cover takes its place.
    /// </summary>
    public static MediaRef? For(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.Hero is not null || game.IsLocked(MetadataFields.Hero))
        {
            return game.Hero;
        }

        return FromScreenshots(game.Screenshots) ?? game.Cover;
    }

    /// <summary>The screenshot that may stand in for a background, or null.</summary>
    public static MediaRef? FromScreenshots(IEnumerable<MediaRef> screenshots)
    {
        ArgumentNullException.ThrowIfNull(screenshots);
        return screenshots.Take(ScreenshotsConsidered).FirstOrDefault(IsSuitable);
    }

    // Screenshots saved before sources reported ratings and sizes fall back to the NSFW flag.
    internal static bool IsSuitable(MediaRef shot) =>
        shot.Display is not null
        && (shot.IsSafe ?? !shot.IsNsfw)
        && (shot is not { Width: { } width, Height: { } height } || width >= height * MinAspect);
}
