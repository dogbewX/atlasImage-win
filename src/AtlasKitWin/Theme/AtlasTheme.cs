using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using AtlasKitWin.Tokens;
using Microsoft.Win32;

namespace AtlasKitWin.Theme;

/// <summary>
/// Applies AtlasKit tokens to Avalonia resources and synchronizes Windows immersive dark titlebars.
/// </summary>
public static class AtlasTheme
{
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

    public static void ApplyToApplication(Application app, bool? forceDark = null)
    {
        var isDark = forceDark ?? IsSystemDarkMode();
        app.RequestedThemeVariant = isDark ? ThemeVariant.Dark : ThemeVariant.Light;
        ApplyResources(app.Resources, isDark);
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

        // Align Fluent theme accent and backgrounds with AtlasKit tokens
        resources["SystemAccentColor"] = accent;
        resources["AtlasSansFont"] = new FontFamily(AtlasTypography.SansFamily);
        resources["AtlasMonoFont"] = new FontFamily(AtlasTypography.MonoFamily);
    }

    /// <summary>
    /// Synchronizes the Win32 DWM titlebar dark/light appearance for an Avalonia Window.
    /// </summary>
    public static void ApplyWindowChrome(Window window, bool? forceDark = null)
    {
        var isDark = forceDark ?? IsSystemDarkMode();
        window.Background = AtlasDesignTokens.Surface.ForTheme(isDark).ToBrush();
        window.Foreground = AtlasDesignTokens.Ink.ForTheme(isDark).ToBrush();

        void ApplyDwm()
        {
            var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero) return;
            int darkVal = isDark ? 1 : 0;
            // DWMWA_USE_IMMERSIVE_DARK_MODE = 20 (Windows 10 2004+ / Windows 11)
            DwmSetWindowAttribute(handle, 20, ref darkVal, sizeof(int));
        }

        if (window.TryGetPlatformHandle() is not null)
            ApplyDwm();
        else
            window.Opened += (_, _) => ApplyDwm();
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
