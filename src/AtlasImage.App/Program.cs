using Avalonia;
using Avalonia.Threading;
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
            // Another instance is already running in the system tray: hand our files to it and exit
            // without starting Avalonia.
            var files = SingleInstanceIpc.CollectFileArguments(args);
            if (!SingleInstanceIpc.TrySendFiles(SingleInstanceIpc.PipeNameForCurrentUser, files, TimeSpan.FromMilliseconds(1500)))
                AppLogger.Warn("IPC", $"Could not hand off {files.Count} file(s) to the running instance.");
            return 0;
        }

        InstallExceptionHandlers();

        AppLogger.Info("App", $"Starting {Product.Name} {Product.Version} on Windows.");
        return BuildAvaloniaApp()
            // Dispatcher.UIThread must not be touched before platform setup, or Avalonia locks in a null dispatcher.
            .AfterSetup(_ => Dispatcher.UIThread.UnhandledException += (_, e) =>
                e.Handled = AppLogger.HandleUnhandledException("Dispatcher", e.Exception, AppSettings.Shared.DebugMode))
            .StartWithClassicDesktopLifetime(args);
    }

    /// <summary>
    /// Always-on exception guard; DebugMode is read when each event fires. The Dispatcher handler is
    /// attached in <c>AfterSetup</c> in <see cref="Main"/>, once Avalonia's platform is initialised.
    /// </summary>
    private static void InstallExceptionHandlers()
    {
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            if (AppLogger.HandleUnhandledException("UnobservedTask", e.Exception, AppSettings.Shared.DebugMode))
                e.SetObserved();
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var ex = e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString() ?? "Unknown fatal exception");
            AppLogger.HandleUnhandledException("AppDomain", ex, AppSettings.Shared.DebugMode);
        };
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
