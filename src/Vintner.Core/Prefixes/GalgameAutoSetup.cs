using Microsoft.Extensions.Logging;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Metadata;
using Vintner.Core.Settings;

namespace Vintner.Core.Prefixes;

/// <summary>
/// Applies the visual novel template (Galgame, or the one chosen in the settings) to the prefix of newly added Windows games that look like
/// visual novels (docs/modules/03-prefix.md §4, "auto inference"). Prefixes that already have
/// a template, shared and external prefixes are left alone.
/// </summary>
public sealed partial class GalgameAutoSetup(
    LibraryService library,
    PrefixService prefixes,
    PrefixTemplateService templates,
    ISettingsService settings,
    ILogger<GalgameAutoSetup> logger)
{
    private readonly ILogger<GalgameAutoSetup> _logger = logger;

    public void Attach() =>
        library.Changed += (_, change) =>
        {
            if (change is { Kind: LibraryChangeKind.Added, Game: { Kind: GameKind.Translated } game } && settings.Current.Fonts.AutoGalgameTemplate)
            {
                _ = ApplyAsync(game);
            }
        };

    /// <summary>Applies the suggested template when the game looks like a visual novel; returns whether it did.</summary>
    public async Task<bool> ApplyAsync(Game game, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        try
        {
            if (!await Task.Run(() => VisualNovelHints.Detect(game.InstallDirectory, game.Title), cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            var prefix = await prefixes.EnsureForGameAsync(game, cancellationToken).ConfigureAwait(false);
            if (prefix.TemplateId is not null || prefix.IsShared || prefix.IsExternal)
            {
                return false;
            }

            var template = templates.ForVisualNovel(game);
            prefixes.ApplyTemplate(prefix, template);
            LogApplied(template.Id, game.Title);
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            LogFailed(ex, game.Id);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying template {Template} to the new visual novel {Title}")]
    private partial void LogApplied(string template, string title);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Automatic Galgame setup failed for {GameId}")]
    private partial void LogFailed(Exception exception, Guid gameId);
}
