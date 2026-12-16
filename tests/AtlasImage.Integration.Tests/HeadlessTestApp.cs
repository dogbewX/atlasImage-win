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
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<HeadlessTestApp>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
