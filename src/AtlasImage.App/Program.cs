using Avalonia;
using AtlasImage.Core;

namespace AtlasImage.App;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\com.dogbew.AtlasImage.win";

    [STAThread]
    public static int Main(string[] args)
    {
        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            // Another instance is already running in the system tray.
            return 0;
        }

        if (AppSettings.Shared.DebugMode)
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                try
                {
                    Directory.CreateDirectory(AppLogger.LogDirectory);
                    var crashFile = Path.Combine(AppLogger.LogDirectory, $"crash-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.txt");
                    File.WriteAllText(crashFile, e.ExceptionObject?.ToString() ?? "Unknown fatal exception");
                }
                catch { }
            };
        }

        AppLogger.Info("App", $"Starting {Product.Name} {Product.Version} on Windows.");
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
