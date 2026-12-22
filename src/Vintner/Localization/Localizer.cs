using System.Globalization;
using System.Resources;
using Vintner.Core.Localization;

namespace Vintner.Localization;

/// <summary>
/// Resolves UI strings from <c>Strings.resx</c> for the current UI culture and
/// notifies bindings when the culture changes (runtime language switching).
/// </summary>
public sealed class Localizer
{
    private static readonly ResourceManager Resources =
        new("Vintner.Localization.Strings", typeof(Localizer).Assembly);

    public static Localizer Instance { get; } = new();

    private Localizer()
    {
    }

    public CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo(UiLanguage.Fallback);

    /// <summary>Raised on the thread that called <see cref="SetCulture"/> (the UI thread).</summary>
    public event EventHandler? CultureChanged;

    public string this[string key] => Get(key);

    public void SetCulture(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        if (Equals(culture, Culture))
        {
            return;
        }

        Culture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// For tests, which start one app after another in the same process: the view models of
    /// an app that is gone must not react to a language change in the next one.
    /// </summary>
    internal void ForgetSubscribers() => CultureChanged = null;

    /// <summary>Returns the translated string, falling back to English, then to the key itself.</summary>
    public string Get(string key) => Resources.GetString(key, Culture) ?? key;

    /// <summary>The localized string, or null when the key does not exist.</summary>
    public string? TryGet(string key) => Resources.GetString(key, Culture);

    /// <summary>Formats a <see cref="LocalizableText"/> replacing named <c>{placeholders}</c>.</summary>
    public string Format(LocalizableText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var template = Get(text.Key);
        if (text.Arguments is null or { Count: 0 })
        {
            return template;
        }

        // Arguments may themselves be localizable (e.g. a template name inside a task title).
        var arguments = text.Arguments.Values.Any(v => v is LocalizableText)
            ? text.Arguments.ToDictionary(kv => kv.Key, kv => kv.Value is LocalizableText nested ? Format(nested) : kv.Value)
            : text.Arguments;
        return TextTemplate.Format(template, arguments, Culture);
    }

    /// <summary>An observable that emits the current translation and re-emits on culture changes.</summary>
    public IObservable<string> Observe(string key) => new LocalizedObservable(this, () => Get(key));

    public IObservable<string> Observe(LocalizableText text) => new LocalizedObservable(this, () => Format(text));

    private sealed class LocalizedObservable(Localizer localizer, Func<string> resolve) : IObservable<string>
    {
        public IDisposable Subscribe(IObserver<string> observer)
        {
            void OnChanged(object? sender, EventArgs e) => observer.OnNext(resolve());

            localizer.CultureChanged += OnChanged;
            observer.OnNext(resolve());
            return new Subscription(() => localizer.CultureChanged -= OnChanged);
        }
    }

    private sealed class Subscription(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;

        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}
