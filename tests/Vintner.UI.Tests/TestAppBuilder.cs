using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Vintner.Localization;

namespace Vintner.UI.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Vintner.App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont()
        .With(new FontManagerOptions
        {
            DefaultFamilyName = "fonts:Inter#Inter",
            FontFallbacks = UiFonts.CreateFallbacks("zh-Hans"),
        });
}

/// <summary>
/// One headless Avalonia session shared by all UI tests. Test bodies are dispatched
/// onto its UI thread. (Avalonia.Headless.XUnit is not used because it is not
/// binary compatible with xunit.v3 4.x.)
/// </summary>
internal static class Ui
{
    private static readonly Lazy<HeadlessUnitTestSession> Session =
        new(() => HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder)));

    public static Task Run(Func<Task> body) =>
        Session.Value.Dispatch(async () =>
        {
            await body();
            return true;
        }, TestContext.Current.CancellationToken);
}
