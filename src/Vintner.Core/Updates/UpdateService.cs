using Microsoft.Extensions.Logging;
using Vintner.Core.Net;
using Vintner.Core.Settings;

namespace Vintner.Core.Updates;

/// <summary>A newer version of Vintner. <see cref="Notes"/> is Markdown as published.</summary>
public sealed record AvailableUpdate(AppVersion Version, string Tag, string? Notes, DateTimeOffset? PublishedAt)
{
    public Uri Page => new($"https://github.com/{UpdateService.Repository}/releases/tag/{Uri.EscapeDataString(Tag)}");
}

/// <summary>Looks for a newer Vintner among its published releases. It only finds; it installs nothing.</summary>
public sealed partial class UpdateService(IReleaseClient releases, ISettingsService settings, TimeProvider time, ILogger<UpdateService> logger)
{
    public const string Repository = "Guang233/Vintner";

    /// <summary>Automatic checks are at least this far apart.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>After a failed automatic check.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

    private DateTimeOffset? _failedAt;

    /// <summary>The version this is; tests set their own.</summary>
    public string CurrentVersion { get; set; } = Diagnostics.SystemInfo.Version;

    /// <summary>Whether an automatic check is wanted and due.</summary>
    public bool IsDue
    {
        get
        {
            var now = time.GetUtcNow();
            var updates = settings.Current.Updates;
            return updates.CheckAutomatically
                && !(_failedAt is { } failed && now - failed < RetryAfter)
                && !(updates.LastCheckedAt is { } last && last <= now && now - last < Interval); // a clock once set to the future must not end the checks
        }
    }

    /// <summary>Asks GitHub. Null: this is the newest version. Throws when GitHub cannot be reached.</summary>
    public async Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken = default)
    {
        AvailableUpdate? found;
        try
        {
            found = Newest(await releases.GetFreshReleasesAsync(Repository, cancellationToken).ConfigureAwait(false), CurrentVersion);
        }
        catch
        {
            _failedAt = time.GetUtcNow();
            throw;
        }

        _failedAt = null;
        var now = time.GetUtcNow();
        await settings.UpdateAsync(s => s with { Updates = s.Updates with { LastCheckedAt = now } }, cancellationToken).ConfigureAwait(false);
        LogChecked(CurrentVersion, found?.Tag ?? "nothing newer");
        return found;
    }

    /// <summary>What the last check found, without the network.</summary>
    public async Task<AvailableUpdate?> RecallAsync(CancellationToken cancellationToken = default) =>
        settings.Current.Updates.LastCheckedAt is null
            ? null
            : Newest(await releases.GetSavedReleasesAsync(Repository, cancellationToken).ConfigureAwait(false), CurrentVersion);

    /// <summary>
    /// The newest release after <paramref name="current"/>. Test releases are only offered to those who
    /// run one, or as long as there is nothing else.
    /// </summary>
    public static AvailableUpdate? Newest(IReadOnlyList<ReleaseInfo> releases, string current)
    {
        ArgumentNullException.ThrowIfNull(releases);
        if (!AppVersion.TryParse(current, out var running))
        {
            return null;
        }

        var known = releases
            .Select(r => (Release: r, Version: AppVersion.TryParse(r.Tag, out var version) ? version : null))
            .Where(r => r.Version is not null)
            .Select(r => (r.Release, Version: r.Version!, IsTest: r.Release.IsPrerelease || r.Version!.Label is not null))
            .ToList();
        var testsToo = running.Label is not null
            || known.Any(r => r.IsTest && r.Version.CompareTo(running) == 0)
            || known.All(r => r.IsTest);
        return known
            .Where(r => (testsToo || !r.IsTest) && r.Version.CompareTo(running) > 0)
            .OrderByDescending(r => r.Version, Comparer<AppVersion>.Create((a, b) => a.CompareTo(b)))
            .Select(r => new AvailableUpdate(r.Version, r.Release.Tag, r.Release.Notes, r.Release.PublishedAt))
            .FirstOrDefault();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Checked for updates of Vintner {Current}: {Found}")]
    private partial void LogChecked(string current, string found);
}
