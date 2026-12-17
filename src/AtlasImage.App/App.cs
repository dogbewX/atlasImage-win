using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AtlasImage.CaptureWin;
using AtlasImage.Core;
using AtlasImage.Destinations;
using AtlasImage.EditorUI;
using AtlasImage.Hotkeys;
using AtlasImage.SettingsUI;
using AtlasKitWin.License;
using AtlasKitWin.Theme;
using AtlasKitWin.Tokens;
using AtlasKitWin.Updates;
using SkiaSharp;

namespace AtlasImage.App;

public sealed class App : Application
{
    private Services? _services;
    private EditorLauncherImpl? _editorLauncher;
    private Win32HotkeyService? _winHotkeys;
    private CaptureCoordinator? _coordinator;
    private NativeTrayHost? _trayHost;
    private TrayPopupWindow? _activeTrayPopup;
    private SKBitmap? _defaultTraySkBitmap;
    private Bitmap? _appIconBitmap;
    private SettingsWindow? _settingsWindow;
    private UpdateChecker? _updateChecker;
    private UpdateInfo? _availableUpdate;
    private DispatcherTimer? _dailyUpdateTimer;
    private IDisposable? _ipcServer;

    private static readonly IReadOnlyList<AtlasAcknowledgement> Acknowledgements =
    [
        new("AtlasKit", "Atlas Suite End User License Agreement", "https://github.com/dogbewX/AtlasKit"),
        new("Avalonia UI", "MIT License", "https://avaloniaui.net"),
        new("SkiaSharp", "MIT License", "https://github.com/mono/SkiaSharp")
    ];

    public override void Initialize()
    {
        Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        var mode = AppSettings.Shared.Appearance;
        AtlasTheme.ApplyToApplication(this, mode switch
        {
            AppearanceMode.Dark => true,
            AppearanceMode.Light => false,
            _ => null
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var args = desktop.Args ?? [];

            LoadAppIcons();
            var settings = AppSettings.Shared;

            // 1. First-run Atlas Suite EULA v1 gate
            if (!AtlasEula.IsAccepted(settings.AcceptedEulaVersion, args))
            {
                var eulaWin = new LicenseAgreementWindow(Product.Name, acknowledgements: Acknowledgements);
                eulaWin.Closed += (_, _) =>
                {
                    if (!eulaWin.Accepted)
                    {
                        desktop.Shutdown(0);
                        return;
                    }
                    settings.AcceptedEulaVersion = AtlasEula.Version;
                    settings.AcceptedEulaDate = DateTimeOffset.UtcNow;
                    BootstrapApplication(desktop, settings, args);
                };
                eulaWin.Show();
            }
            else
            {
                BootstrapApplication(desktop, settings, args);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void BootstrapApplication(IClassicDesktopStyleApplicationLifetime desktop, AppSettings settings, string[] args)
    {
        var notifier = new WinNotifier(settings);
        notifier.ToastRequested += (title, body, file) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                var toast = new ToastNotificationWindow(title, body, file);
                toast.Show();
            });
        };

        _editorLauncher = new EditorLauncherImpl(settings, notifier);
        var editorLauncher = _editorLauncher;
        var destinations = new List<IDestination>
        {
            new EditorDestination(editorLauncher),
            new ClipboardDestination(),
            new FileDestination(settings),
            new MailDestination(),
            new ShareDestination(),
            new PrintDestination()
        };
        editorLauncher.AttachDestinations(destinations);

        _winHotkeys = new Win32HotkeyService(settings);
        _services = new Services
        {
            Settings = settings,
            Capturer = new WindowsCapturer(),
            Overlay = new WindowsSelectionOverlay(settings),
            Hotkeys = _winHotkeys,
            Destinations = destinations,
            Picker = new WindowsDestinationPicker(),
            Editor = editorLauncher,
            Notifier = notifier
        };

        _coordinator = new CaptureCoordinator(
            _services,
            _winHotkeys,
            onCountdownTick: sec => Dispatcher.UIThread.Post(() => UpdateTrayCountdownIcon(sec)),
            onAlert: msg => Dispatcher.UIThread.Post(() => ShowAlert("AtlasImage", msg)));

        _winHotkeys.ActionTriggered += act => _coordinator.Trigger(act);

        SetupTrayIcon(desktop);
        SetupUpdateChecker(settings);

        // Files forwarded by later launches ("Open With › AtlasImage" while already running).
        _ipcServer = SingleInstanceIpc.StartServer(
            SingleInstanceIpc.PipeNameForCurrentUser,
            paths => Dispatcher.UIThread.Post(() => HandleForwardedFiles(paths)));

        desktop.Exit += (_, _) =>
        {
            _ipcServer?.Dispose();
            _dailyUpdateTimer?.Stop();
            _winHotkeys?.Dispose();
            _trayHost?.Dispose();
            _defaultTraySkBitmap?.Dispose();
        };

        // Open any image file passed on command line ("Open With › AtlasImage")
        foreach (var arg in args)
        {
            if (!arg.StartsWith('-') && File.Exists(arg) && ImageImporter.IsSupportedImageFile(arg))
                editorLauncher.OpenFile(arg);
        }

        // First-launch Welcome window
        if (!settings.HasCompletedOnboarding)
        {
            var welcome = new WelcomeWindow(settings, _winHotkeys, _appIconBitmap);
            welcome.Show();
            welcome.Activate();
        }
    }

    private void HandleForwardedFiles(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            _services?.Notifier.Notify("AtlasImage", "AtlasImage is already running in the system tray.");
            return;
        }
        foreach (var p in paths)
        {
            if (File.Exists(p) && ImageImporter.IsSupportedImageFile(p))
                _editorLauncher?.OpenFile(p);
            else
                AppLogger.Warn("IPC", "Skipped forwarded path that is missing or not a supported image.");
        }
    }

    private void SetupTrayIcon(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var iconBmp = _defaultTraySkBitmap ?? new SKBitmap(32, 32);
        _trayHost = new NativeTrayHost(iconBmp, "AtlasImage — Click or right-click for menu");
        _trayHost.MenuRequested += (x, y) => Dispatcher.UIThread.Post(() => ShowTrayPopup(desktop, x, y));
    }

    private void ShowTrayPopup(IClassicDesktopStyleApplicationLifetime desktop, int x, int y)
    {
        if (_services is null) return;
        if (_activeTrayPopup is not null)
        {
            _activeTrayPopup.Close();
            _activeTrayPopup = null;
            return;
        }

        var items = TrayMenuBuilder.Build(
            _services.Settings,
            new TrayMenuCommands(this, desktop),
            _services.Hotkeys.GetDisplayString,
            hasHotkeyFailures: _services.Hotkeys.HasRegistrationFailures,
            _availableUpdate?.Version,
            Win32Clipboard.HasImage());
        // The hotkey-failure banner opens Settings straight on the Hotkeys tab.
        items = items
            .Select(e => e.Title == TrayMenuBuilder.HotkeyFailureTitle
                ? e with { Action = () => ShowSettings("Hotkeys") }
                : e)
            .ToList();

        var popup = new TrayPopupWindow(x, y, items);
        _activeTrayPopup = popup;
        popup.Closed += (_, _) => { if (ReferenceEquals(_activeTrayPopup, popup)) _activeTrayPopup = null; };
        popup.Show();
        popup.Activate();
    }

    /// <summary>Forwards tray menu commands from <see cref="TrayMenuBuilder"/> to the app's existing handlers.</summary>
    private sealed class TrayMenuCommands(App app, IClassicDesktopStyleApplicationLifetime desktop) : ITrayMenuCommands
    {
        public void Trigger(ShortcutAction action, bool adjustLastRegionRequested = false) =>
            app._coordinator?.Trigger(action, adjustLastRegionRequested);
        public void OpenNewImage() => app._services?.Editor.OpenNewBlank();
        public void OpenImage() => _ = app.OpenImageFromTrayAsync();
        public void OpenClipboardImage() => app._services?.Editor.OpenFromClipboard();
        public void OpenRecentFile(string path) => app._services?.Editor.OpenFile(path);
        public void ShowSettings() => app.ShowSettings();
        public void ShowUpdate()
        {
            if (app._availableUpdate is { } upd) app.ShowUpdateDialog(upd);
        }
        public void CheckForUpdates() => _ = app.RunUpdateCheckAsync(UpdateCheckTrigger.Manual);
        public void ShowAbout() => app.ShowAbout();
        public void Quit() => desktop.Shutdown(0);
    }

    private void UpdateTrayCountdownIcon(int? secondsRemaining)
    {
        if (_trayHost is null) return;
        if (secondsRemaining is null)
        {
            if (_defaultTraySkBitmap is not null) _trayHost.SetIcon(_defaultTraySkBitmap);
            return;
        }

        using var bmp = new SKBitmap(32, 32, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.Transparent);
            var accent = AtlasDesignTokens.Accent.Dark;
            using var bg = new SKPaint { Color = new SKColor(accent.R, accent.G, accent.B, 255), Style = SKPaintStyle.Fill, IsAntialias = true };
            c.DrawCircle(16, 16, 14, bg);
            using var tp = new SKPaint
            {
                Color = SKColors.White,
                TextSize = 20f,
                IsAntialias = true,
                TextAlign = SKTextAlign.Center,
                Typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default
            };
            var fm = tp.FontMetrics;
            c.DrawText(secondsRemaining.Value.ToString(), 16, 16 - (fm.Ascent + fm.Descent) / 2f, tp);
        }
        _trayHost.SetIcon(bmp);
    }

    private async Task OpenImageFromTrayAsync()
    {
        var helper = new Window { Width = 1, Height = 1, ShowInTaskbar = false, Opacity = 0 };
        helper.Show();
        try
        {
            var files = await helper.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open Image",
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.tif", "*.tiff", "*.webp", "*.heic"] }]
            });
            foreach (var f in files)
                if (f.TryGetLocalPath() is { } p) _services?.Editor.OpenFile(p);
        }
        finally
        {
            helper.Close();
        }
    }

    private void ShowSettings(string? initialTab = null)
    {
        if (_services is null) return;
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            if (initialTab is not null) _settingsWindow.SelectTab(initialTab);
            return;
        }
        var hotkeys = _services.Hotkeys;
        var win = new SettingsWindow(_services.Settings, hotkeys, ShowAbout);
        _settingsWindow = win;
        win.Closed += (_, _) =>
        {
            hotkeys.Resume("settingsClosed");
            if (ReferenceEquals(_settingsWindow, win)) _settingsWindow = null;
        };
        if (initialTab is not null) win.SelectTab(initialTab);
        win.Show();
        win.Activate();
    }

    private void ShowAbout()
    {
        var win = new AboutWindow(Product.Name, Product.Version, Product.RepoUrl, _appIconBitmap, Acknowledgements);
        win.Show();
        win.Activate();
    }

    private void SetupUpdateChecker(AppSettings settings)
    {
        _updateChecker = new UpdateChecker(Product.Name, Product.Slug, Product.Version);
        bool isDebug =
#if DEBUG
            true;
#else
            false;
#endif
        if (settings.NotifyAboutNewVersions && !isDebug)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(UpdateChecker.FirstCheckDelay);
                await RunUpdateCheckAsync(UpdateCheckTrigger.Launch);
            });
        }

        _dailyUpdateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _dailyUpdateTimer.Tick += async (_, _) =>
        {
            if (UpdateChecker.ShouldCheckOnTimer(DateTimeOffset.UtcNow, settings.LastUpdateCheck, settings.NotifyAboutNewVersions, isDebug))
                await RunUpdateCheckAsync(UpdateCheckTrigger.Scheduled);
        };
        _dailyUpdateTimer.Start();
    }

    private async Task RunUpdateCheckAsync(UpdateCheckTrigger trigger)
    {
        if (_updateChecker is null || _services is null) return;
        var (outcome, checkedAt) = await _updateChecker.CheckAsync();
        if (checkedAt is { } dt) _services.Settings.LastUpdateCheck = dt;

        var pres = _updateChecker.ResolvePresentation(trigger, outcome, _services.Settings.SkippedUpdateVersion);
        Dispatcher.UIThread.Post(() =>
        {
            if (outcome.Status == UpdateCheckStatus.UpdateAvailable && outcome.Info is not null)
            {
                _availableUpdate = outcome.Info;
            }

            switch (pres.Kind)
            {
                case UpdatePresentationKind.Dialog when pres.Info is not null:
                    ShowUpdateDialog(pres.Info);
                    break;
                case UpdatePresentationKind.BannerOnly when pres.Info is not null:
                    _editorLauncher?.ShowUpdateBanner(pres.Info.Version, () =>
                        Process.Start(new ProcessStartInfo(pres.Info.DownloadUrl.ToString()) { UseShellExecute = true }));
                    _services.Notifier.Notify("Update Available", $"{Product.Name} {pres.Info.Version} is available.");
                    break;
                case UpdatePresentationKind.Message when !string.IsNullOrEmpty(pres.Message):
                    ShowAlert("Check for Updates", pres.Message);
                    break;
            }
        });
    }

    private void ShowUpdateDialog(UpdateInfo info)
    {
        var isDark = AtlasTheme.IsDark;
        var dlBtn = new Button { Content = "Download", Background = AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush(), Foreground = AtlasDesignTokens.OnAccent.ForTheme(isDark).ToBrush(), IsDefault = true };
        var laterBtn = new Button { Content = "Later", IsCancel = true };
        var skipBtn = new Button { Content = "Skip This Version" };

        var dlg = new Window
        {
            Title = "Update Available",
            Width = 420,
            Height = 190,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new StackPanel
            {
                Margin = new Thickness(AtlasSpacing.S20),
                Spacing = AtlasSpacing.S12,
                Children =
                {
                    new TextBlock { Text = $"{Product.Name} {info.Version} is available.", FontSize = AtlasTypography.HeadlineSize, FontWeight = FontWeight.Bold },
                    new TextBlock { Text = "Download the latest Windows build from AtlasSuite. AtlasImage never installs updates automatically.", TextWrapping = TextWrapping.Wrap, FontSize = AtlasTypography.CalloutSize },
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { skipBtn, laterBtn, dlBtn } }
                }
            }
        };
        AtlasTheme.ApplyWindowChrome(dlg, isDark);
        dlBtn.Click += (_, _) => { Process.Start(new ProcessStartInfo(info.DownloadUrl.ToString()) { UseShellExecute = true }); dlg.Close(); };
        laterBtn.Click += (_, _) => dlg.Close();
        skipBtn.Click += (_, _) => { if (_services is not null) _services.Settings.SkippedUpdateVersion = info.Version; dlg.Close(); };
        dlg.Show();
        dlg.Activate();
    }

    private static void ShowAlert(string title, string message)
    {
        var isDark = AtlasTheme.IsDark;
        var ok = new Button { Content = "OK", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true, IsCancel = true };
        var dlg = new Window
        {
            Title = title,
            Width = 400,
            Height = 170,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new StackPanel
            {
                Margin = new Thickness(AtlasSpacing.S20),
                Spacing = AtlasSpacing.S12,
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    ok
                }
            }
        };
        AtlasTheme.ApplyWindowChrome(dlg, isDark);
        ok.Click += (_, _) => dlg.Close();
        dlg.Show();
        dlg.Activate();
    }

    private void LoadAppIcons()
    {
        try
        {
            using var s32 = AssetLoader.Open(new Uri("avares://AtlasImage/Assets/app-icon-32.png"));
            _defaultTraySkBitmap = SKBitmap.Decode(s32);
            using var s128 = AssetLoader.Open(new Uri("avares://AtlasImage/Assets/app-icon-128.png"));
            _appIconBitmap = new Bitmap(s128);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("App", $"Could not load embedded icons: {ex.Message}");
        }
    }
}
