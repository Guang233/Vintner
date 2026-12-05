namespace Vintner.Core.Localization;

/// <summary>
/// A user-facing text produced by non-UI code. Core and infrastructure never
/// produce translated strings themselves; they emit a resource key plus named
/// arguments and the UI resolves it with the current culture.
/// </summary>
/// <param name="Key">Resource key, e.g. <c>Task.DownloadRunner.Title</c>.</param>
/// <param name="Arguments">Named format arguments, e.g. <c>{ "name": "GE-Proton9-20" }</c>.</param>
public sealed record LocalizableText(string Key, IReadOnlyDictionary<string, object?>? Arguments = null)
{
    public static LocalizableText Of(string key) => new(key);

    public static LocalizableText Of(string key, params (string Name, object? Value)[] arguments) =>
        new(key, arguments.ToDictionary(a => a.Name, a => a.Value, StringComparer.Ordinal));

    public override string ToString() => Key;
}

/// <summary>An exception that carries a message meant for the user.</summary>
public interface IHasUserMessage
{
    LocalizableText? UserMessage { get; }
}
