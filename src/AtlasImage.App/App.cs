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
    private TrayIcon? _trayIcon;
    private WindowIcon? _defaultTrayIcon;
    private Bitmap? _appIconBitmap;
    private SettingsWindow? _settingsWindow;
    private UpdateChecker? _updateChecker;
    private UpdateInfo? _availableUpdate;
    private DispatcherTimer? _dailyUpdateTimer;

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
        settings.SettingChanged += _ => Dispatcher.UIThread.Post(RebuildTrayMenu);

        SetupTrayIcon(desktop);
        SetupUpdateChecker(settings);

        desktop.Exit += (_, _) =>
        {
            _dailyUpdateTimer?.Stop();
            _winHotkeys?.Dispose();
            _trayIcon?.Dispose();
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

    private void SetupTrayIcon(IClassicDesktopStyleApplicationLifetime desktop)
    {
        _trayIcon = new TrayIcon
        {
            Icon = _defaultTrayIcon,
            ToolTipText = "AtlasImage — Screenshot & Annotation Tool"
        };
        _trayIcon.Clicked += (_, _) => _coordinator?.Trigger(ShortcutAction.CaptureArea);
        RebuildTrayMenu();
        var icons = new TrayIcons { _trayIcon };
        TrayIcon.SetIcons(this, icons);
    }

    private void RebuildTrayMenu()
    {
        if (_trayIcon is null || _services is null) return;
        var menu = new NativeMenu();

        NativeMenuItem Item(string title, ShortcutAction? act, Action onClick, bool enabled = true)
        {
            var shortcut = act is { } a ? _services.Hotkeys.GetDisplayString(a) : null;
            var header = string.IsNullOrEmpty(shortcut) ? title : $"{title}  ({shortcut})";
            var mi = new NativeMenuItem(header) { IsEnabled = enabled };
            mi.Click += (_, _) => onClick();
            return mi;
        }

        menu.Add(Item("Capture Area", ShortcutAction.CaptureArea, () => _coordinator!.Trigger(ShortcutAction.CaptureArea)));
        menu.Add(Item("Capture Window", ShortcutAction.CaptureWindow, () => _coordinator!.Trigger(ShortcutAction.CaptureWindow)));
        menu.Add(Item("Capture Full Screen", ShortcutAction.CaptureFullscreen, () => _coordinator!.Trigger(ShortcutAction.CaptureFullscreen)));
        menu.Add(Item("Capture All Displays", ShortcutAction.CaptureAllDisplays, () => _coordinator!.Trigger(ShortcutAction.CaptureAllDisplays)));

        bool hasLast = _services.Settings.LastRegionRect is not null;
        menu.Add(Item("Capture Last Region Again", ShortcutAction.CaptureLastRegion, () => _coordinator!.Trigger(ShortcutAction.CaptureLastRegion), hasLast));
        menu.Add(Item("Adjust Last Region…", null, () => _coordinator!.Trigger(ShortcutAction.CaptureLastRegion, adjustLastRegionRequested: true), hasLast));
        menu.Add(Item("Capture After Delay", ShortcutAction.CaptureWithDelay, () => _coordinator!.Trigger(ShortcutAction.CaptureWithDelay)));

        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item("New Image…", null, () => _services.Editor.OpenNewBlank()));
        menu.Add(Item("Open Image…", null, async () => await OpenImageFromTrayAsync()));
        var recentSub = new NativeMenu();
        if (_services.Settings.RecentFiles.Count == 0)
        {
            recentSub.Add(new NativeMenuItem("(Empty)") { IsEnabled = false });
        }
        else
        {
            foreach (var rf in _services.Settings.RecentFiles)
            {
                var p = rf;
                var rmi = new NativeMenuItem(Path.GetFileName(p));
                rmi.Click += (_, _) => { if (File.Exists(p)) _services.Editor.OpenFile(p); };
                recentSub.Add(rmi);
            }
            recentSub.Add(new NativeMenuItemSeparator());
            var clearRecent = new NativeMenuItem("Clear Menu");
            clearRecent.Click += (_, _) => _services.Settings.ClearRecentFiles();
            recentSub.Add(clearRecent);
        }
        menu.Add(new NativeMenuItem("Open Recent") { Menu = recentSub });
        menu.Add(Item("Open Clipboard Image in Editor", ShortcutAction.OpenEditorFromClipboard, () => _services.Editor.OpenFromClipboard()));

        menu.Add(new NativeMenuItemSeparator());
        if (_availableUpdate is { } upd)
            menu.Add(Item($"Update Available: {upd.Version}…", null, () => ShowUpdateDialog(upd)));
        menu.Add(Item("Check for Updates…", null, async () => await RunUpdateCheckAsync(UpdateCheckTrigger.Manual)));
        menu.Add(Item("Settings…", null, ShowSettings));
        menu.Add(Item("About AtlasImage", null, ShowAbout));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item("Quit AtlasImage", null, () =>
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d) d.Shutdown(0);
        }));

        _trayIcon.Menu = menu;
    }

    private void UpdateTrayCountdownIcon(int? secondsRemaining)
    {
        if (_trayIcon is null) return;
        if (secondsRemaining is null)
        {
            _trayIcon.Icon = _defaultTrayIcon;
            return;
        }

        // Render crisp 32x32 circular countdown badge icon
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
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var ms = new MemoryStream(data.ToArray());
        _trayIcon.Icon = new WindowIcon(ms);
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
                FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.tif", "*.tiff", "*.webp"] }]
            });
            foreach (var f in files)
                if (f.TryGetLocalPath() is { } p) _services?.Editor.OpenFile(p);
        }
        finally
        {
            helper.Close();
        }
    }

    private void ShowSettings()
    {
        if (_services is null) return;
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(_services.Settings, _services.Hotkeys, ShowAbout);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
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
                RebuildTrayMenu();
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
            _defaultTrayIcon = new WindowIcon(s32);
            using var s128 = AssetLoader.Open(new Uri("avares://AtlasImage/Assets/app-icon-128.png"));
            _appIconBitmap = new Bitmap(s128);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("App", $"Could not load embedded icons: {ex.Message}");
        }
    }
}
