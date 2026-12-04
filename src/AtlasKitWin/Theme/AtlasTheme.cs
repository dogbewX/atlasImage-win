using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using AtlasKitWin.Tokens;
using Microsoft.Win32;

namespace AtlasKitWin.Theme;

/// <summary>
/// Manages System / Dark / Light AtlasKit appearance across Avalonia resources and Win32 DWM titlebars.
/// </summary>
public static class AtlasTheme
{
    private static bool? _overrideDark;

    public static event Action<bool>? ThemeChanged;

    public static bool IsSystemDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("AppsUseLightTheme");
            if (val is int i) return i == 0;
        }
        catch
        {
            // Fallback to dark theme if registry read fails.
        }
        return true;
    }

    /// <summary>
    /// Current effective dark-mode flag honoring explicit Dark/Light override or Windows System theme.
    /// </summary>
    public static bool IsDark => _overrideDark ?? IsSystemDarkMode();

    /// <summary>
    /// Sets the app-wide theme override: null = System, true = Dark, false = Light.
    /// </summary>
    public static void SetAppearance(bool? forceDark, Application? app = null)
    {
        _overrideDark = forceDark;
        var effectiveDark = IsDark;
        var targetApp = app ?? Application.Current;
        if (targetApp is not null)
        {
            targetApp.RequestedThemeVariant = effectiveDark ? ThemeVariant.Dark : ThemeVariant.Light;
            ApplyResources(targetApp.Resources, effectiveDark);
        }
        ThemeChanged?.Invoke(effectiveDark);
    }

    public static void ApplyToApplication(Application app, bool? forceDark = null)
    {
        SetAppearance(forceDark, app);
    }

    public static void ApplyResources(IResourceDictionary resources, bool isDark)
    {
        void SetColor(string key, AtlasRgb rgb)
        {
            var c = rgb.ToAvaloniaColor();
            resources[key] = c;
            resources[key + "Brush"] = new SolidColorBrush(c);
        }

        SetColor("AtlasSurface", AtlasDesignTokens.Surface.ForTheme(isDark));
        SetColor("AtlasSurfaceMuted", AtlasDesignTokens.SurfaceMuted.ForTheme(isDark));
        SetColor("AtlasChrome", AtlasDesignTokens.Chrome.ForTheme(isDark));
        SetColor("AtlasControl", AtlasDesignTokens.Control.ForTheme(isDark));
        SetColor("AtlasBorder", AtlasDesignTokens.Border.ForTheme(isDark));
        SetColor("AtlasInk", AtlasDesignTokens.Ink.ForTheme(isDark));
        SetColor("AtlasInkMuted", AtlasDesignTokens.InkMuted.ForTheme(isDark));
        SetColor("AtlasAccent", AtlasDesignTokens.Accent.ForTheme(isDark));
        SetColor("AtlasOnAccent", AtlasDesignTokens.OnAccent.ForTheme(isDark));
        SetColor("AtlasSelection", AtlasDesignTokens.Selection.ForTheme(isDark));
        SetColor("AtlasDanger", AtlasDesignTokens.Danger.ForTheme(isDark));
        SetColor("AtlasStateWorking", AtlasDesignTokens.StateWorking.ForTheme(isDark));
        SetColor("AtlasStateBlocked", AtlasDesignTokens.StateBlocked.ForTheme(isDark));
        SetColor("AtlasStateDone", AtlasDesignTokens.StateDone.ForTheme(isDark));

        var accent = AtlasDesignTokens.Accent.ForTheme(isDark).ToAvaloniaColor();
        resources["AtlasRowSelectedBrush"] = new SolidColorBrush(accent, AtlasOpacity.RowSelected);
        resources["AtlasRowActiveBrush"] = new SolidColorBrush(accent, AtlasOpacity.RowActive);

        resources["SystemAccentColor"] = accent;
        resources["AtlasSansFont"] = new FontFamily(AtlasTypography.SansFamily);
        resources["AtlasMonoFont"] = new FontFamily(AtlasTypography.MonoFamily);
    }

    /// <summary>
    /// Synchronizes Win32 DWM titlebar and window ground with current AtlasKit theme and subscribes to live changes.
    /// </summary>
    public static void ApplyWindowChrome(Window window, bool? forceDark = null)
    {
        void Apply(bool dark)
        {
            window.Background = AtlasDesignTokens.Surface.ForTheme(dark).ToBrush();
            window.Foreground = AtlasDesignTokens.Ink.ForTheme(dark).ToBrush();
            var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero) return;
            int darkVal = dark ? 1 : 0;
            DwmSetWindowAttribute(handle, 20, ref darkVal, sizeof(int));
        }

        var initialDark = forceDark ?? IsDark;
        Apply(initialDark);

        if (window.TryGetPlatformHandle() is null)
            window.Opened += (_, _) => Apply(forceDark ?? IsDark);

        if (forceDark is null)
        {
            Action<bool> onChanged = dark => Avalonia.Threading.Dispatcher.UIThread.Post(() => Apply(dark));
            ThemeChanged += onChanged;
            window.Closed += (_, _) => ThemeChanged -= onChanged;
        }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
