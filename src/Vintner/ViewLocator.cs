using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Vintner.ViewModels;
using Vintner.ViewModels.Dialogs;
using Vintner.ViewModels.Library;
using Vintner.ViewModels.Pages;
using Vintner.ViewModels.Runtime;
using Vintner.Views.Dialogs;
using Vintner.Views.Library;
using Vintner.Views.Pages;
using Vintner.Views.Runtime;

namespace Vintner;

/// <summary>
/// Maps page view models to views. Explicit (no reflection) so it is trim-safe.
/// </summary>
public sealed class ViewLocator : IDataTemplate
{
    private static readonly Dictionary<Type, Func<Control>> Views = new()
    {
        [typeof(LibraryPageViewModel)] = () => new LibraryPageView(),
        [typeof(StatsPageViewModel)] = () => new StatsPageView(),
        [typeof(SteamPageViewModel)] = () => new SteamPageView(),
        [typeof(RuntimePageViewModel)] = () => new RuntimePageView(),
        [typeof(SettingsPageViewModel)] = () => new SettingsPageView(),
        [typeof(GameDetailViewModel)] = () => new GameDetailView(),
        [typeof(AddGameDialogViewModel)] = () => new AddGameDialogView(),
        [typeof(RemoveGameDialogViewModel)] = () => new RemoveGameDialogView(),
        [typeof(LaunchPreviewDialogViewModel)] = () => new LaunchPreviewDialogView(),
        [typeof(ConfirmDialogViewModel)] = () => new ConfirmDialogView(),
        [typeof(SessionDialogViewModel)] = () => new SessionDialogView(),
        [typeof(CloseChoiceDialogViewModel)] = () => new CloseChoiceDialogView(),
        [typeof(MatchDialogViewModel)] = () => new MatchDialogView(),
        [typeof(ImageViewerDialogViewModel)] = () => new ImageViewerDialogView(),
        [typeof(ArtworkDialogViewModel)] = () => new ArtworkDialogView(),
        [typeof(CreatePrefixDialogViewModel)] = () => new CreatePrefixDialogView(),
        [typeof(TemplateEditorDialogViewModel)] = () => new TemplateEditorDialogView(),
        [typeof(SaveTemplateDialogViewModel)] = () => new SaveTemplateDialogView(),
        [typeof(RegistryKeyDialogViewModel)] = () => new RegistryKeyDialogView(),
        [typeof(CleanUpDialogViewModel)] = () => new CleanUpDialogView(),
        [typeof(GameSavesViewModel)] = () => new GameSavesView(),
        [typeof(GameRuntimeViewModel)] = () => new GameRuntimeView(),
        [typeof(LaunchOptionsEditorViewModel)] = () => new LaunchOptionsEditorView(),
        [typeof(InstallDialogViewModel)] = () => new InstallDialogView(),
        [typeof(ArchiveDialogViewModel)] = () => new ArchiveDialogView(),
        [typeof(CollectionMembershipDialogViewModel)] = () => new CollectionMembershipDialogView(),
        [typeof(CollectionEditorDialogViewModel)] = () => new CollectionEditorDialogView(),
        [typeof(BatchAddDialogViewModel)] = () => new BatchAddDialogView(),
        [typeof(LogViewerDialogViewModel)] = () => new LogViewerDialogView(),
        [typeof(ErrorDetailsDialogViewModel)] = () => new ErrorDetailsDialogView(),
        [typeof(ImportDialogViewModel)] = () => new ImportDialogView(),
    };

    public Control? Build(object? param) =>
        param is not null && Views.TryGetValue(param.GetType(), out var factory)
            ? factory()
            : new TextBlock { Text = "View not found: " + param?.GetType().FullName };

    public bool Match(object? data) => data is ViewModelBase && Views.ContainsKey(data.GetType());
}
