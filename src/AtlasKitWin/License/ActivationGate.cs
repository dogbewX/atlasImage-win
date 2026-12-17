using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AtlasKitWin.License;

/// <summary>
/// Brings a gating window (e.g. the first-run License Agreement) to the foreground as the active
/// window with its default control focused, even when the app was launched from another focused
/// app or a login item (Mac Issue #2 / v1.0.12). Never throws.
/// </summary>
public static class ActivationGate
{
    public static void Attach(Window window, Control? defaultFocus)
    {
        DispatcherTimer? retry = null;

        void Focus() => Dispatcher.UIThread.Post(() =>
        {
            try { defaultFocus?.Focus(); } catch { }
        }, DispatcherPriority.Input);

        window.Opened += (_, _) =>
        {
            try { window.Activate(); } catch { }
            Focus();
            if (!window.IsActive) ForceForeground(window);

            retry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            retry.Tick += (_, _) =>
            {
                retry?.Stop();
                if (!window.IsVisible || window.IsActive) return;
                ForceForeground(window);
                try { window.Activate(); } catch { }
                Focus();
            };
            retry.Start();
        };

        window.Closed += (_, _) =>
        {
            retry?.Stop();
            retry = null;
        };
    }

    private static void ForceForeground(Window window)
    {
        try
        {
            var hwnd = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (hwnd == IntPtr.Zero) return;

            var wasTopmost = window.Topmost;
            if (!wasTopmost) window.Topmost = true;
            SetForegroundWindow(hwnd);
            Dispatcher.UIThread.Post(() =>
            {
                try { window.Topmost = wasTopmost; } catch { }
            }, DispatcherPriority.Background);
        }
        catch
        {
            // Foreground fallback is best-effort only.
        }
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
}
