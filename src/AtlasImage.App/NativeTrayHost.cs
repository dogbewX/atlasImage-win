using System.Runtime.InteropServices;
using AtlasImage.Core;
using SkiaSharp;

namespace AtlasImage.App;

/// <summary>
/// Native Win32 Shell_NotifyIconW tray host on a dedicated lightweight message loop thread.
/// Avoids Avalonia's downward-clipping native popup menu by delivering exact screen coordinates
/// for both left-click and right-click so our AtlasKit TrayPopupWindow clamps strictly on screen.
/// </summary>
internal sealed unsafe class NativeTrayHost : IDisposable
{
    private const uint WM_APP_TRAY = 0x8001;
    private const uint WM_USER_SETICON = 0x0401;
    private const uint WM_QUIT = 0x0012;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_CONTEXTMENU = 0x007B;

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;

    private readonly string _tooltip;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly Thread _thread;
    private readonly WndProcDelegate _wndProc;

    private IntPtr _hwnd;
    private uint _threadId;
    private uint _taskbarCreatedMsg;
    private IntPtr _currentHIcon;
    private IntPtr _pendingHIcon;
    private readonly object _iconLock = new();
    private bool _disposed;

    public event Action<int, int>? MenuRequested;

    public NativeTrayHost(SKBitmap initialIcon, string tooltip)
    {
        _tooltip = tooltip;
        _currentHIcon = CreateHIconFromBitmap(initialIcon);
        _wndProc = WndProc;

        _thread = new Thread(MessageLoop)
        {
            Name = "AtlasImage.TrayHost",
            IsBackground = true
        };
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(3));
    }

    public void SetIcon(SKBitmap bitmap)
    {
        if (_disposed) return;
        var next = CreateHIconFromBitmap(bitmap);
        if (next == IntPtr.Zero) return;
        lock (_iconLock)
        {
            if (_pendingHIcon != IntPtr.Zero) DestroyIcon(_pendingHIcon);
            _pendingHIcon = next;
        }
        if (_hwnd != IntPtr.Zero)
            PostMessageW(_hwnd, WM_USER_SETICON, IntPtr.Zero, IntPtr.Zero);
    }

    private void MessageLoop()
    {
        _threadId = GetCurrentThreadId();
        _taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");

        var className = "AtlasImageTrayHost_" + Environment.ProcessId;
        var hInst = GetModuleHandleW(null);
        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = hInst,
            lpszClassName = className
        };
        RegisterClassExW(ref wc);

        // Must be a real (hidden) top-level window rather than HWND_MESSAGE so TaskbarCreated broadcasts arrive
        _hwnd = CreateWindowExW(0, className, "AtlasImageTray", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
        AddTrayIcon();
        _ready.Set();

        while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }

        RemoveTrayIcon();
        if (_hwnd != IntPtr.Zero) DestroyWindow(_hwnd);
        _hwnd = IntPtr.Zero;
        if (_currentHIcon != IntPtr.Zero) { DestroyIcon(_currentHIcon); _currentHIcon = IntPtr.Zero; }
        lock (_iconLock)
        {
            if (_pendingHIcon != IntPtr.Zero) { DestroyIcon(_pendingHIcon); _pendingHIcon = IntPtr.Zero; }
        }
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_APP_TRAY)
        {
            uint ev = (uint)(lParam.ToInt64() & 0xFFFF);
            if (ev is WM_RBUTTONUP or WM_LBUTTONUP or WM_CONTEXTMENU)
            {
                var (ax, ay) = GetTrayAnchorPoint();
                MenuRequested?.Invoke(ax, ay);
            }
            return IntPtr.Zero;
        }

        if (msg == WM_USER_SETICON)
        {
            IntPtr next;
            lock (_iconLock)
            {
                next = _pendingHIcon;
                _pendingHIcon = IntPtr.Zero;
            }
            if (next != IntPtr.Zero)
            {
                var old = _currentHIcon;
                _currentHIcon = next;
                ModifyTrayIcon();
                if (old != IntPtr.Zero) DestroyIcon(old);
            }
            return IntPtr.Zero;
        }

        if (_taskbarCreatedMsg != 0 && msg == _taskbarCreatedMsg)
        {
            AddTrayIcon();
            return IntPtr.Zero;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void AddTrayIcon()
    {
        if (_hwnd == IntPtr.Zero) return;
        var nid = BuildNid(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        Shell_NotifyIconW(NIM_ADD, ref nid);
    }

    private void ModifyTrayIcon()
    {
        if (_hwnd == IntPtr.Zero) return;
        var nid = BuildNid(NIF_ICON);
        Shell_NotifyIconW(NIM_MODIFY, ref nid);
    }

    private void RemoveTrayIcon()
    {
        if (_hwnd == IntPtr.Zero) return;
        var nid = BuildNid(0);
        Shell_NotifyIconW(NIM_DELETE, ref nid);
    }

    private (int X, int Y) GetTrayAnchorPoint()
    {
        try
        {
            var id = new NOTIFYICONIDENTIFIER
            {
                cbSize = (uint)sizeof(NOTIFYICONIDENTIFIER),
                hWnd = _hwnd,
                uID = 1
            };
            if (Shell_NotifyIconGetRect(ref id, out var rc) == 0 && rc.Right > rc.Left && rc.Bottom > rc.Top)
            {
                return ((rc.Left + rc.Right) / 2, rc.Top);
            }
        }
        catch { }

        GetCursorPos(out var pt);
        return (pt.X, pt.Y);
    }

    private NOTIFYICONDATAW BuildNid(uint flags)
    {
        var nid = new NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = _hwnd,
            uID = 1,
            uFlags = flags,
            uCallbackMessage = WM_APP_TRAY,
            hIcon = _currentHIcon
        };
        if ((flags & NIF_TIP) != 0)
        {
            int len = Math.Min(_tooltip.Length, 127);
            for (int i = 0; i < len; i++) nid.szTip[i] = _tooltip[i];
            nid.szTip[len] = '\0';
        }
        return nid;
    }

    public static IntPtr CreateHIconFromBitmap(SKBitmap source)
    {
        using var resized = source.Width == 32 && source.Height == 32
            ? source.Copy()
            : source.Resize(new SKImageInfo(32, 32, SKColorType.Bgra8888, SKAlphaType.Premul), SKFilterQuality.High);
        if (resized is null) return IntPtr.Zero;

        int w = resized.Width, h = resized.Height;
        var bmi = new BITMAPV5HEADER
        {
            bV5Size = (uint)sizeof(BITMAPV5HEADER),
            bV5Width = w,
            bV5Height = -h, // top-down
            bV5Planes = 1,
            bV5BitCount = 32,
            bV5Compression = 3, // BI_BITFIELDS
            bV5RedMask = 0x00FF0000,
            bV5GreenMask = 0x0000FF00,
            bV5BlueMask = 0x000000FF,
            bV5AlphaMask = 0xFF000000
        };

        var screenDc = GetDC(IntPtr.Zero);
        IntPtr hColor = IntPtr.Zero;
        IntPtr hMask = IntPtr.Zero;
        try
        {
            hColor = CreateDIBSection(screenDc, ref bmi, 0, out var bitsPtr, IntPtr.Zero, 0);
            if (hColor == IntPtr.Zero || bitsPtr == IntPtr.Zero) return IntPtr.Zero;
            Buffer.MemoryCopy((void*)resized.GetPixels(), (void*)bitsPtr, w * h * 4, w * h * 4);
            hMask = CreateBitmap(w, h, 1, 1, IntPtr.Zero);
            var ii = new ICONINFO
            {
                fIcon = true,
                hbmMask = hMask,
                hbmColor = hColor
            };
            return CreateIconIndirect(ref ii);
        }
        finally
        {
            if (hColor != IntPtr.Zero) DeleteObject(hColor);
            if (hMask != IntPtr.Zero) DeleteObject(hMask);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_threadId != 0) PostThreadMessageW(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _ready.Dispose();
    }

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NOTIFYICONIDENTIFIER
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public POINT pt; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize, style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        public fixed char szTip[128];
        public uint dwState, dwStateMask;
        public fixed char szInfo[256];
        public uint uTimeoutOrVersion;
        public fixed char szInfoTitle[64];
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPV5HEADER
    {
        public uint bV5Size;
        public int bV5Width, bV5Height;
        public ushort bV5Planes, bV5BitCount;
        public uint bV5Compression, bV5SizeImage;
        public int bV5XPelsPerMeter, bV5YPelsPerMeter;
        public uint bV5ClrUsed, bV5ClrImportant;
        public uint bV5RedMask, bV5GreenMask, bV5BlueMask, bV5AlphaMask, bV5CSType;
        public fixed byte bV5Endpoints[36];
        public uint bV5GammaRed, bV5GammaGreen, bV5GammaBlue, bV5Intent, bV5ProfileData, bV5ProfileSize, bV5Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot, yHotspot;
        public IntPtr hbmMask, hbmColor;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? lpModuleName);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowExW(uint exStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG lpMsg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref MSG lpMsg);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string lpString);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("user32.dll")] private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPV5HEADER pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, IntPtr lpBits);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr ho);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);
    [DllImport("shell32.dll")] private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER identifier, out RECT iconLocation);
}
