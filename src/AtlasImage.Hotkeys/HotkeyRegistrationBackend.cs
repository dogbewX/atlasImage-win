using System.Runtime.InteropServices;

namespace AtlasImage.Hotkeys;

/// <summary>
/// Registers and unregisters global hotkeys. Injectable so registration logic can be tested without Win32.
/// </summary>
public interface IHotkeyRegistrationBackend
{
    bool TryRegister(nint hwnd, int id, uint modifiers, uint vk, out int win32Error);
    bool Unregister(nint hwnd, int id);
}

/// <summary>Production backend calling user32 RegisterHotKey/UnregisterHotKey.</summary>
public sealed class Win32HotkeyBackend : IHotkeyRegistrationBackend
{
    public bool TryRegister(nint hwnd, int id, uint modifiers, uint vk, out int win32Error)
    {
        if (RegisterHotKey(hwnd, id, modifiers, vk))
        {
            win32Error = 0;
            return true;
        }
        win32Error = Marshal.GetLastWin32Error();
        return false;
    }

    public bool Unregister(nint hwnd, int id) => UnregisterHotKey(hwnd, id);

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(nint hWnd, int id);
}
