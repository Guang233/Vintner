namespace Vintner.Core.Platform;

/// <summary>Locales the C library can use (<c>locale -a</c>); Wine needs the one a game asks for.</summary>
public interface ISystemLocales
{
    bool IsAvailable(string locale);
}
