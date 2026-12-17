using Avalonia;
using Avalonia.Headless;
using AtlasImage.Integration.Tests;

[assembly: AvaloniaTestApplication(typeof(HeadlessTestApp))]

namespace AtlasImage.Integration.Tests;

/// <summary>
/// Minimal Avalonia application for [AvaloniaFact] tests; plain [Fact] tests do not use it.
/// </summary>
public sealed class HeadlessTestApp : Application
{
    // Same base theme as the real app, so windows get templates (visual tree, overlay layer)
    // and flyouts/popups can open headless.
    public override void Initialize() => Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<HeadlessTestApp>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
