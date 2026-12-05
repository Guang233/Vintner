using Material.Icons;

namespace Vintner.ViewModels.Pages;

public sealed class LibraryPageViewModel() : PageViewModel("Nav.Library", MaterialIconKind.GamepadVariantOutline);

public sealed class StatsPageViewModel() : PageViewModel("Nav.Stats", MaterialIconKind.ChartBar);

public sealed class SteamPageViewModel() : PageViewModel("Nav.Steam", MaterialIconKind.Steam);

/// <summary>Runners, prefixes, components, fonts and templates. Linux only.</summary>
public sealed class RuntimePageViewModel() : PageViewModel("Nav.Runtime", MaterialIconKind.Wrench);
