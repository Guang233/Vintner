using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using Vintner.Core.Net;
using Vintner.Core.Prefixes;
using Vintner.Core.Runners;
using Vintner.Core.Settings;
using Vintner.Core.Tasks;
using Vintner.Localization;
using Vintner.Services;
using Vintner.ViewModels.Dialogs;

namespace Vintner.ViewModels.Runtime;

/// <summary>An installed runner row.</summary>
public sealed partial class RunnerItemViewModel(Runner runner, RuntimePageViewModel page) : ViewModelBase
{
    public Runner Runner { get; } = runner;

    public string Name => Runner.DisplayName;

    public string Family => Runner.Family;

    public string TypeText => Runner.Type.ToString();

    public string OriginText => RunnerChoices.OriginText(Runner.Origin);

    public string Location => Runner.Path.Length > 0 ? Runner.Path : Runner.Executable;

    public bool CanDelete => Runner.CanDelete;

    [RelayCommand]
    private void OpenFolder() => UiShell.OpenFolder(Runner.Path.Length > 0 ? Runner.Path : Path.GetDirectoryName(Runner.Executable)!);

    [RelayCommand]
    private Task Delete() => page.ConfirmDeleteRunnerAsync(this);
}

/// <summary>A downloaded DXVK / VKD3D-Proton / DXVK-NVAPI release.</summary>
public sealed partial class ComponentItemViewModel(InstalledComponent component, RuntimePageViewModel page) : ViewModelBase
{
    public InstalledComponent Component { get; } = component;

    public string Name => Component.DisplayName;

    public string Location => Component.Path;

    [RelayCommand]
    private void OpenFolder() => UiShell.OpenFolder(Component.Path);

    [RelayCommand]
    private void Delete() => page.ConfirmDeleteComponent(this);
}

/// <summary>A newer build of an installed runner or component.</summary>
public sealed partial class UpdateItemViewModel(RunnerUpdate update, RuntimePageViewModel page) : ViewModelBase
{
    public RunnerUpdate Update { get; } = update;

    public string Name => Update.Release.Tag;

    /// <summary>Which project it is from and what is installed now.</summary>
    public string Detail => Format.Text("Runtime.Update.Detail", ("family", Update.Source.Family), ("installed", Update.Installed));

    public string Size => Update.Source.FindAsset(Update.Release, Update.Variant) is { Size: > 0 } asset ? Format.Size(asset.Size) : string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    public partial bool IsQueued { get; set; }

    private bool CanInstall() => !IsQueued;

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private void Install() => page.InstallUpdate(this);
}

/// <summary>A downloadable release row.</summary>
public sealed partial class ReleaseItemViewModel(RunnerSource source, ReleaseInfo release, string variant, bool installed, RuntimePageViewModel page)
    : ViewModelBase
{
    public ReleaseInfo Release { get; } = release;

    public string Tag => Release.Tag;

    public string Published => Release.PublishedAt is { } date ? Format.RelativeDate(date) : string.Empty;

    public string Size => source.FindAsset(Release, variant) is { Size: > 0 } asset ? $"{asset.Size / 1024d / 1024d:0} MB" : string.Empty;

    public bool IsAvailable => source.FindAsset(Release, variant) is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstall))]
    public partial bool IsInstalled { get; set; } = installed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstall))]
    public partial bool IsQueued { get; set; }

    public bool CanInstall => IsAvailable && !IsInstalled && !IsQueued;

    [RelayCommand]
    private void Install()
    {
        IsQueued = true;
        page.Install(source, Release, variant);
    }
}

/// <summary>A prefix row.</summary>
public sealed partial class PrefixItemViewModel(Prefix prefix, int games, string runnerText, RuntimePageViewModel page) : ViewModelBase
{
    public Prefix Prefix { get; } = prefix;

    public string Name => Prefix.Name;

    public string PathText => Prefix.Path;

    public bool IsShared => Prefix.IsShared;

    public string TypeText => Prefix.RunnerType.ToString();

    public string RunnerText { get; } = runnerText;

    /// <summary>"DXVK 3.2, VKD3D-Proton 3.2", empty without components.</summary>
    public string ComponentsText => Format.List(Prefix.Components.Select(c => $"{ComponentLayout.Name(c.Kind)} {c.Version}"));

    public bool HasComponents => Prefix.Components.Count > 0;

    public string GamesText { get; } = Format.Text("Prefix.Games", ("count", games));

    public bool IsInitialized => PrefixLayout.IsInitialized(Prefix.Path);

    public string StateText => Localizer.Instance[IsInitialized ? "Prefix.State.Ready" : "Prefix.State.Uninitialized"];

    [RelayCommand]
    private void OpenFolder() => UiShell.OpenFolder(PrefixLayout.DriveC(Prefix.Path) ?? Prefix.Path);

    [RelayCommand]
    private void WineConfig() => page.RunTool(Prefix, PrefixTool.WineConfig);

    [RelayCommand]
    private void Delete() => page.ConfirmDeletePrefix(this);
}

/// <summary>An external tool row (umu-run, winetricks, wrappers).</summary>
public sealed partial class ToolItemViewModel(ToolStatus status, string descriptionKey, Action? install) : ViewModelBase
{
    public string Name => status.Name;

    public string Description => Localizer.Instance[descriptionKey];

    public bool IsAvailable => status.IsAvailable;

    public string StatusText => status.Origin switch
    {
        ToolOrigin.System => Localizer.Instance["Tool.Status.System"],
        ToolOrigin.Managed => Localizer.Instance["Tool.Status.Managed"],
        _ => Localizer.Instance["Tool.Status.Missing"],
    };

    public string? Location => status.Path;

    public bool CanInstall => install is not null && status.Origin != ToolOrigin.System;

    public string InstallText => Localizer.Instance[status.Origin == ToolOrigin.Managed ? "Tool.Update" : "Tool.Install"];

    [RelayCommand]
    private void Install() => install?.Invoke();
}

/// <summary>A download source in the runners tab's "get more" island.</summary>
public sealed record SourceLink(OptionItem Option, string Name, string Repository);

/// <summary>Runners, prefixes and tools (docs/06-ui-design.md §4.5). Linux only.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Reliability",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "Singleton page; the token source is disposed when replaced.")]
public sealed partial class RuntimePageViewModel : PageViewModel
{
    private readonly RunnerService _runners;
    private readonly RunnerInstaller _installer;
    private readonly PrefixService _prefixes;
    private readonly PrefixTemplateService _templates;
    private readonly RunnerUpdateService _updates;
    private readonly RunnerRemovalService _removal;
    private readonly ISettingsService _settings;
    private readonly UiShell _shell;
    private bool _syncing;
    private CancellationTokenSource? _releaseLoad;

    public RuntimePageViewModel(
        RunnerService runners,
        RunnerInstaller installer,
        PrefixService prefixes,
        PrefixTemplateService templates,
        RunnerUpdateService updates,
        RunnerRemovalService removal,
        ISettingsService settings,
        UiShell shell)
        : base("Nav.Runtime", MaterialIconKind.Wrench)
    {
        _runners = runners;
        _installer = installer;
        _prefixes = prefixes;
        _templates = templates;
        _updates = updates;
        _removal = removal;
        _settings = settings;
        _shell = shell;

        Sources = RunnerSources.All.Where(s => !s.Deprecated)
            .Select(s => OptionItem.Fixed(s, $"{s.Family} ({(s.Component is null ? s.Type.ToString() : Localizer.Instance["Runtime.Component"])})"))
            .ToList();
        SourceLinks = Sources.Select(o => (RunnerSource)o.Value)
            .Select((source, i) => new SourceLink(Sources[i], source.Family, source.Repo.Split('/')[0]))
            .ToList();
        _runners.Changed += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            RebuildRunners();
            RebuildTools();
            RefreshInstalledFlags();
        });
        _prefixes.Changed += (_, _) => Dispatcher.UIThread.Post(() => LoadPrefixesAsync().Forget());
        _updates.Changed += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            RebuildUpdates();
            AnnounceUpdatesAsync().Forget();
        });
        _templates.Changed += (_, _) => Dispatcher.UIThread.Post(RebuildTemplates);
        _settings.Changed += (_, _) => Dispatcher.UIThread.Post(RebuildRunners);
        Localizer.Instance.CultureChanged += (_, _) =>
        {
            RebuildRunners();
            RebuildTools();
            RebuildUpdates();
            LoadPrefixesAsync().Forget();
        };

        UseUmu = settings.Current.Runners.UseUmu;
        CheckUpdates = settings.Current.Runners.CheckUpdates;
        _runners.CleanupStaleFiles(DateTimeOffset.UtcNow);
        _runners.Refresh();
        RebuildRunners();
        RebuildTools();
        LoadPrefixesAsync().Forget();
        SelectedSource = Sources.Count > 0 ? Sources[0] : null;
    }

    public const int DownloadsTab = 1;

    /// <summary>Selected tab; release lists are fetched only once the downloads tab is opened.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunnersTab), nameof(IsDownloadsTab), nameof(IsPrefixesTab), nameof(IsTemplatesTab), nameof(IsToolsTab))]
    public partial int SelectedTab { get; set; }

    public bool IsRunnersTab => SelectedTab == 0;

    public bool IsDownloadsTab => SelectedTab == DownloadsTab;

    public bool IsPrefixesTab => SelectedTab == 2;

    public const int TemplatesTab = 3;

    public bool IsTemplatesTab => SelectedTab == TemplatesTab;

    public bool IsToolsTab => SelectedTab == 4;

    /// <summary>Opens the downloads tab on <paramref name="link"/>'s source.</summary>
    [RelayCommand]
    private void BrowseSource(SourceLink link)
    {
        SelectedSource = link.Option;
        SelectedTab = DownloadsTab;
    }

    partial void OnSelectedTabChanged(int value)
    {
        if (value == DownloadsTab && Releases.Count == 0 && !IsLoadingReleases)
        {
            _ = LoadReleases();
        }
    }

    // ---- Updates (docs/modules/02-runners.md §5.1) ----
    private readonly HashSet<string> _queuedUpdates = [];
    private bool _announcing;

    /// <summary>The user wants to see this page (from a toast).</summary>
    public event EventHandler? ShowRequested;

    public ObservableCollection<UpdateItemViewModel> Updates { get; } = [];

    public bool HasUpdates => Updates.Count > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckForUpdatesCommand))]
    public partial bool IsCheckingUpdates { get; set; }

    [ObservableProperty]
    public partial bool CheckUpdates { get; set; }

    partial void OnCheckUpdatesChanged(bool value)
    {
        if (value != _settings.Current.Runners.CheckUpdates)
        {
            _settings.UpdateAsync(s => s with { Runners = s.Runners with { CheckUpdates = value } }).Forget();
        }
    }

    private void RebuildUpdates()
    {
        Updates.Clear();
        foreach (var update in _updates.Updates)
        {
            Updates.Add(new UpdateItemViewModel(update, this) { IsQueued = _queuedUpdates.Contains(update.Key) });
        }

        OnPropertyChanged(nameof(HasUpdates));
    }

    /// <summary>Each new build is announced once, not on every start.</summary>
    private async Task AnnounceUpdatesAsync()
    {
        if (_announcing || IsCheckingUpdates)
        {
            return;
        }

        _announcing = true;
        try
        {
            if (await _updates.TakeUnannouncedAsync() is { Count: > 0 } fresh)
            {
                _shell.Info(
                    Localizer.Instance["Runtime.Updates.Found"],
                    Format.List(fresh.Select(u => u.Release.Tag)),
                    Localizer.Instance["Runtime.Updates.Show"],
                    () =>
                    {
                        SelectedTab = 0;
                        ShowRequested?.Invoke(this, EventArgs.Empty);
                    });
            }
        }
        finally
        {
            _announcing = false;
        }
    }

    private bool CanCheckForUpdates() => !IsCheckingUpdates;

    [RelayCommand(CanExecute = nameof(CanCheckForUpdates))]
    private async Task CheckForUpdates()
    {
        IsCheckingUpdates = true;
        try
        {
            var failure = await _updates.CheckAsync();
            RebuildUpdates();

            // The list on this page already shows them.
            await _updates.TakeUnannouncedAsync();
            if (failure is not null)
            {
                _shell.Error(Localizer.Instance["Runtime.Updates.Failed"], UiShell.Describe(failure));
            }
            else if (!HasUpdates)
            {
                _shell.Info(Localizer.Instance["Runtime.Updates.None"]);
            }
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    internal void InstallUpdate(UpdateItemViewModel item)
    {
        var update = item.Update;
        item.IsQueued = true;
        _queuedUpdates.Add(update.Key);
        TrackUpdateAsync(_installer.EnqueueInstall(update.Source, update.Release, update.Variant), update.Key).Forget();
    }

    // A failed or cancelled download can be tried again.
    private async Task TrackUpdateAsync(BackgroundTask task, string key)
    {
        await task.Completion;
        _queuedUpdates.Remove(key);
        RebuildUpdates();
    }

    [RelayCommand]
    private async Task CleanUp()
    {
        var old = await _removal.FindOldAsync();
        if (old.Count == 0)
        {
            _shell.Info(Localizer.Instance["Runtime.CleanUp.None"]);
            return;
        }

        var sizes = await Task.Run(() => old.Select(o => RunnerRemovalService.SizeOf(o.Path)).ToList());
        _shell.ShowDialog(dialog => new CleanUpDialogViewModel(dialog, old.Zip(sizes), async selected =>
        {
            foreach (var build in selected)
            {
                try
                {
                    await _removal.DeleteAsync(build);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or RunnerException)
                {
                    _shell.Error(ex);
                }
            }
        }));
    }

    // ---- Runners ----
    public ObservableCollection<RunnerItemViewModel> Installed { get; } = [];

    public bool HasRunners => Installed.Count > 0;

    public ObservableCollection<ComponentItemViewModel> Components { get; } = [];

    public bool HasComponents => Components.Count > 0;

    [ObservableProperty]
    public partial List<OptionItem> DefaultChoices { get; set; } = [];

    [ObservableProperty]
    public partial OptionItem? SelectedDefault { get; set; }

    // ---- Downloads ----
    public IReadOnlyList<OptionItem> Sources { get; }

    public IReadOnlyList<SourceLink> SourceLinks { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SourceDescription), nameof(SourceRepository))]
    public partial OptionItem? SelectedSource { get; set; }

    /// <summary>What the selected build is for (ProtonPlus-style one-liner).</summary>
    public string SourceDescription => SelectedSource?.Value is RunnerSource source
        ? Localizer.Instance[source.Component is { } kind ? $"Component.{kind}.Description" : $"Source.{source.Id}.Description"]
        : string.Empty;

    public string SourceRepository => SelectedSource?.Value is RunnerSource source ? $"github.com/{source.Repo}" : string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVariantChoice))]
    public partial List<OptionItem> Variants { get; set; } = [];

    /// <summary>The variant picker is hidden for sources with a single build.</summary>
    public bool HasVariantChoice => Variants.Count > 1;

    [ObservableProperty]
    public partial OptionItem? SelectedVariant { get; set; }

    public ObservableCollection<ReleaseItemViewModel> Releases { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowReleases))]
    public partial bool IsLoadingReleases { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowReleases))]
    public partial string? ReleasesError { get; set; }

    public bool ShowReleases => !IsLoadingReleases && ReleasesError is null;

    // ---- Prefixes ----
    public ObservableCollection<PrefixItemViewModel> Prefixes { get; } = [];

    public bool HasPrefixes => Prefixes.Count > 0;

    // ---- Tools ----
    public ObservableCollection<ToolItemViewModel> Tools { get; } = [];

    [ObservableProperty]
    public partial bool UseUmu { get; set; }

    public string PrefixRoot => _prefixes.PrefixRoot;

    [RelayCommand]
    private void Refresh() => _runners.Refresh();

    [RelayCommand]
    private async Task AddCustom()
    {
        var folder = await UiShell.PickFolderAsync("Runtime.AddCustom.Picker");
        if (folder is null)
        {
            return;
        }

        try
        {
            await _runners.AddCustomAsync(folder);
        }
        catch (RunnerException ex)
        {
            _shell.Error(ex);
        }
    }

    [RelayCommand]
    private async Task LoadReleases()
    {
        if (SelectedSource?.Value is not RunnerSource source)
        {
            return;
        }

        var load = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _releaseLoad, load);
        previous?.Cancel();
        previous?.Dispose();
        var token = load.Token;
        IsLoadingReleases = true;
        ReleasesError = null;
        Releases.Clear();
        try
        {
            var releases = await _runners.GetReleasesAsync(source, token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            var variant = (string?)SelectedVariant?.Value ?? source.Variants[0].Id;
            foreach (var release in releases.Take(20))
            {
                Releases.Add(new ReleaseItemViewModel(source, release, variant, _runners.IsInstalled(source, release, variant), this));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or RunnerException or TaskCanceledException or System.Text.Json.JsonException)
        {
            ReleasesError = UiShell.Describe(ex);
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                IsLoadingReleases = false;
            }
        }
    }

    [RelayCommand]
    private void CreateSharedPrefix()
    {
        var choices = RunnerChoices.Build(_runners, "Runner.Choice.Default");
        _shell.ShowDialog(dialog => new CreatePrefixDialogViewModel(dialog, choices, async (name, reference) =>
        {
            try
            {
                await _prefixes.CreateSharedAsync(name, RunnerRef.Parse(reference));
            }
            catch (Exception ex) when (ex is RunnerException or IOException)
            {
                _shell.Error(ex);
            }
        }));
    }

    [RelayCommand]
    private void OpenPrefixRoot()
    {
        Directory.CreateDirectory(_prefixes.PrefixRoot);
        UiShell.OpenFolder(_prefixes.PrefixRoot);
    }

    internal void Install(RunnerSource source, ReleaseInfo release, string variant) =>
        _installer.EnqueueInstall(source, release, variant);

    internal void RunTool(Prefix prefix, PrefixTool tool) => _prefixes.RunTool(prefix, tool);

    internal async Task ConfirmDeleteRunnerAsync(RunnerItemViewModel item)
    {
        var runner = item.Runner;
        var message = Format.Text(
            runner.Origin == RunnerOrigin.Custom ? "Runtime.DeleteRunner.CustomMessage" : "Runtime.DeleteRunner.Message",
            ("path", runner.Path));
        var usage = await _removal.UsageAsync(runner);
        if (usage.IsUsed)
        {
            var users = usage.Prefixes.Select(p => p.Name);
            if (usage.IsDefault)
            {
                users = users.Prepend(Localizer.Instance["Runtime.DefaultRunner"]);
            }

            var replacement = _removal.ReplacementFor(runner);
            message += "\n\n" + Format.Text(
                "Runtime.DeleteRunner.Users",
                ("users", Format.List(users)),
                ("replacement", replacement.Kind == RunnerRefKind.Latest
                    ? Format.Text("Runtime.DeleteRunner.LatestOf", ("family", replacement.Value))
                    : Localizer.Instance["Runtime.DefaultRunner"]));
        }

        _shell.ShowDialog(dialog => new ConfirmDialogViewModel(
            dialog,
            Format.Text("Runtime.DeleteRunner.Title", ("name", runner.DisplayName)),
            message,
            Localizer.Instance["Common.Delete"],
            async _ =>
            {
                try
                {
                    await _removal.DeleteAsync(runner);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or RunnerException)
                {
                    _shell.Error(ex);
                }
            }));
    }

    internal void ConfirmDeleteComponent(ComponentItemViewModel item)
    {
        var component = item.Component;
        _shell.ShowDialog(dialog => new ConfirmDialogViewModel(
            dialog,
            Format.Text("Runtime.DeleteRunner.Title", ("name", component.DisplayName)),
            Format.Text("Runtime.DeleteComponent.Message", ("path", component.Path)),
            Localizer.Instance["Common.Delete"],
            async _ =>
            {
                try
                {
                    await _runners.DeleteComponentAsync(component);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    _shell.Error(ex);
                }
            }));
    }

    internal void ConfirmDeletePrefix(PrefixItemViewModel item)
    {
        var prefix = item.Prefix;
        _shell.ShowDialog(dialog => new ConfirmDialogViewModel(
            dialog,
            Format.Text("Prefix.Delete.Title", ("name", prefix.Name)),
            Localizer.Instance["Prefix.Delete.Message"],
            Localizer.Instance["Common.Delete"],
            async deleteFiles =>
            {
                try
                {
                    await _prefixes.DeleteAsync(prefix, deleteFiles);
                }
                catch (Exception ex) when (ex is RunnerException or IOException or UnauthorizedAccessException)
                {
                    _shell.Error(ex);
                }
            },
            prefix.IsExternal ? null : Format.Text("Prefix.Delete.Files", ("path", prefix.Path))));
    }

    partial void OnSelectedDefaultChanged(OptionItem? value)
    {
        if (_syncing || value?.Value is not string reference)
        {
            return;
        }

        _runners.SetDefaultAsync(RunnerRef.Parse(reference)).Forget();
    }

    [RelayCommand]
    private void OpenSourceRepository()
    {
        if (SelectedSource?.Value is RunnerSource source)
        {
            UiShell.OpenUrl($"https://github.com/{source.Repo}");
        }
    }

    partial void OnSelectedSourceChanged(OptionItem? value)
    {
        if (value?.Value is not RunnerSource source)
        {
            return;
        }

        var recommended = source.RecommendedVariant(RunnerSources.SupportsX86V3);
        Variants = source.Variants
            .Select(v => OptionItem.Fixed(v.Id, v == recommended ? $"{v.Id} ({Localizer.Instance["Runtime.Recommended"]})" : v.Id))
            .ToList();
        SelectedVariant = Variants.FirstOrDefault(v => (string)v.Value == recommended?.Id) ?? Variants.FirstOrDefault();
    }

    partial void OnSelectedVariantChanged(OptionItem? value)
    {
        if (SelectedTab == DownloadsTab)
        {
            _ = LoadReleases();
        }
    }

    partial void OnUseUmuChanged(bool value)
    {
        if (value != _settings.Current.Runners.UseUmu)
        {
            _settings.UpdateAsync(s => s with { Runners = s.Runners with { UseUmu = value } }).Forget();
        }
    }

    private void RebuildRunners()
    {
        Installed.Clear();
        foreach (var runner in _runners.Runners)
        {
            Installed.Add(new RunnerItemViewModel(runner, this));
        }

        OnPropertyChanged(nameof(HasRunners));
        Components.Clear();
        foreach (var component in _runners.Components)
        {
            Components.Add(new ComponentItemViewModel(component, this));
        }

        OnPropertyChanged(nameof(HasComponents));
        _syncing = true;
        try
        {
            var choices = RunnerChoices.Build(_runners, "Runner.Choice.Automatic");
            SelectedDefault = RunnerChoices.Select(choices, _settings.Current.Runners.DefaultRunner);
            DefaultChoices = choices;
            SelectedDefault = RunnerChoices.Select(choices, _settings.Current.Runners.DefaultRunner);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RebuildTools()
    {
        Tools.Clear();
        Tools.Add(new ToolItemViewModel(_runners.Umu(), "Tool.Umu.Description", () => _installer.EnqueueInstallUmu()));
        Tools.Add(new ToolItemViewModel(_runners.Winetricks(), "Tool.Winetricks.Description", () => _installer.EnqueueInstallWinetricks()));
        Tools.Add(new ToolItemViewModel(_runners.SystemTool("python3"), "Tool.Python.Description", null));
        Tools.Add(new ToolItemViewModel(_runners.SystemTool("gamemoderun"), "Tool.GameMode.Description", null));
        Tools.Add(new ToolItemViewModel(_runners.SystemTool("mangohud"), "Tool.MangoHud.Description", null));
        Tools.Add(new ToolItemViewModel(_runners.SystemTool("gamescope"), "Tool.Gamescope.Description", null));
    }

    private void RefreshInstalledFlags()
    {
        if (SelectedSource?.Value is not RunnerSource source || SelectedVariant?.Value is not string variant)
        {
            return;
        }

        foreach (var item in Releases)
        {
            item.IsInstalled = _runners.IsInstalled(source, item.Release, variant);
            item.IsQueued = false;
        }
    }

    private async Task LoadPrefixesAsync()
    {
        var all = await _prefixes.GetAllAsync();
        var counts = await _prefixes.CountGamesAsync();
        Prefixes.Clear();
        foreach (var prefix in all.OrderByDescending(p => p.IsShared).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var runner = _runners.Resolve(prefix.ParsedRunnerRef, PrefixLayout.IsInitialized(prefix.Path) ? prefix.RunnerType : null);
            var runnerText = prefix.ParsedRunnerRef.Kind == RunnerRefKind.Default
                ? Format.Parenthetical(Localizer.Instance["Runner.Choice.Default"], runner?.DisplayName ?? "—")
                : runner?.DisplayName ?? prefix.RunnerRef;
            Prefixes.Add(new PrefixItemViewModel(prefix, counts.GetValueOrDefault(prefix.Id), runnerText, this));
        }

        OnPropertyChanged(nameof(HasPrefixes));
        _prefixList = all;
        RebuildTemplates();
    }

    // ---- Templates (docs/modules/03-prefix.md §4.1) ----
    private IReadOnlyList<Prefix> _prefixList = [];

    public ObservableCollection<TemplateItemViewModel> BuiltInTemplates { get; } = [];

    public ObservableCollection<TemplateItemViewModel> UserTemplates { get; } = [];

    public bool HasUserTemplates => UserTemplates.Count > 0;

    private void RebuildTemplates()
    {
        TemplateItemViewModel Item(PrefixTemplate t) => new(t, _prefixList.Count(p => p.TemplateId == t.Id), this);
        BuiltInTemplates.Clear();
        foreach (var template in PrefixTemplate.BuiltIn)
        {
            BuiltInTemplates.Add(Item(template));
        }

        UserTemplates.Clear();
        foreach (var template in _templates.User)
        {
            UserTemplates.Add(Item(template));
        }

        OnPropertyChanged(nameof(HasUserTemplates));
    }

    [RelayCommand]
    private void NewTemplate() =>
        OpenTemplateEditor(new PrefixTemplate(string.Empty, null, FontReplacementSet.None, []));

    [RelayCommand]
    private async Task ImportTemplate()
    {
        if (await UiShell.PickFileAsync("Template.Import.Picker") is not { } path)
        {
            return;
        }

        try
        {
            var imported = await _templates.ImportAsync(path);
            _shell.Info(imported.Count > 0
                ? Format.Text("Template.Imported", ("count", imported.Count))
                : Localizer.Instance["Template.ImportedNone"]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _shell.Error(ex);
        }
    }

    internal void EditTemplate(TemplateItemViewModel item) => OpenTemplateEditor(item.Template);

    internal void CopyTemplate(TemplateItemViewModel item) =>
        OpenTemplateEditor(PrefixTemplateService.CopyOf(item.Template, Format.Text("Template.CopyName", ("name", item.Name))));

    private void OpenTemplateEditor(PrefixTemplate template) =>
        _shell.ShowDialog(dialog => new TemplateEditorDialogViewModel(dialog, template, async edited =>
        {
            try
            {
                var saved = await _templates.SaveAsync(edited);
                _shell.Info(Format.Text("Template.Saved", ("name", TemplateText.Name(saved))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                _shell.Error(ex);
            }
        }));

    internal async Task ExportTemplateAsync(TemplateItemViewModel item)
    {
        var name = item.Name;
        if (await UiShell.SaveFileAsync("Template.Export.Picker", FileNameFor(name) + ".json") is not { } path)
        {
            return;
        }

        try
        {
            await PrefixTemplateService.ExportAsync(item.Template with { Name = name }, path);
            _shell.Info(Format.Text("Template.Exported", ("name", name)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _shell.Error(ex);
        }
    }

    // Characters no file system accepts (or that separate paths) become "_".
    private static string FileNameFor(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var safe = new string([.. name.Select(c => invalid.Contains(c) ? '_' : c)]).Trim().Trim('.');
        return safe.Length > 0 ? safe : "template";
    }

    internal void ConfirmDeleteTemplate(TemplateItemViewModel item)
    {
        var template = item.Template;
        _shell.ShowDialog(dialog => new ConfirmDialogViewModel(
            dialog,
            Format.Text("Template.Delete.Title", ("name", item.Name)),
            Localizer.Instance["Template.Delete.Message"],
            Localizer.Instance["Common.Delete"],
            async _ =>
            {
                try
                {
                    await _templates.DeleteAsync(template.Id);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _shell.Error(ex);
                }
            }));
    }
}
