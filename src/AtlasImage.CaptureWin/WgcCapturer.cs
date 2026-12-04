using System.Runtime.InteropServices;
using AtlasImage.Core;
using SkiaSharp;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace AtlasImage.CaptureWin;

/// <summary>
/// Windows.Graphics.Capture (WGC) primary single-frame capturer with D3D11 staging readback.
/// Runs with an 8-second timeout before WindowsCapturer falls back to GDI BitBlt/PrintWindow.
/// </summary>
internal static class WgcCapturer
{
    private static readonly Guid IID_IGraphicsCaptureItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid IID_IDXGIDevice = new("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
    private static readonly Guid IID_IDirect3DDxgiInterfaceAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");

    public static bool IsAvailable()
    {
        try { return GraphicsCaptureSession.IsSupported(); }
        catch { return false; }
    }

    public static async Task<SKBitmap?> TryCaptureWindowAsync(nint hwnd, bool includeCursor, CancellationToken ct)
    {
        if (!IsAvailable() || hwnd == IntPtr.Zero) return null;
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(FlowPolicy.PrimaryCapturerTimeoutSeconds));

            var item = CreateItemForWindow(hwnd);
            if (item is null) return null;
            return await CaptureItemSingleFrameAsync(item, includeCursor, timeoutCts.Token);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Capture.WGC", $"WGC window capture fell back to GDI: {ex.Message}");
            return null;
        }
    }

    public static async Task<SKBitmap?> TryCaptureMonitorAsync(nint hMonitor, bool includeCursor, CancellationToken ct)
    {
        if (!IsAvailable() || hMonitor == IntPtr.Zero) return null;
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(FlowPolicy.PrimaryCapturerTimeoutSeconds));

            var item = CreateItemForMonitor(hMonitor);
            if (item is null) return null;
            return await CaptureItemSingleFrameAsync(item, includeCursor, timeoutCts.Token);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Capture.WGC", $"WGC monitor capture fell back to GDI: {ex.Message}");
            return null;
        }
    }

    private static GraphicsCaptureItem? CreateItemForWindow(nint hwnd)
    {
        var factory = GetActivationFactory();
        if (factory is null) return null;
        var iid = IID_IGraphicsCaptureItem;
        var hr = factory.CreateForWindow(hwnd, ref iid, out var itemPtr);
        if (hr != 0 || itemPtr == IntPtr.Zero) return null;
        try
        {
            return WinRT.MarshalInterface<GraphicsCaptureItem>.FromAbi(itemPtr);
        }
        finally
        {
            Marshal.Release(itemPtr);
        }
    }

    private static GraphicsCaptureItem? CreateItemForMonitor(nint hMonitor)
    {
        var factory = GetActivationFactory();
        if (factory is null) return null;
        var iid = IID_IGraphicsCaptureItem;
        var hr = factory.CreateForMonitor(hMonitor, ref iid, out var itemPtr);
        if (hr != 0 || itemPtr == IntPtr.Zero) return null;
        try
        {
            return WinRT.MarshalInterface<GraphicsCaptureItem>.FromAbi(itemPtr);
        }
        finally
        {
            Marshal.Release(itemPtr);
        }
    }

    private static IGraphicsCaptureItemInterop? GetActivationFactory()
    {
        const string classId = "Windows.Graphics.Capture.GraphicsCaptureItem";
        var hr = WindowsCreateString(classId, (uint)classId.Length, out var hstr);
        if (hr != 0) return null;
        try
        {
            var interopIid = typeof(IGraphicsCaptureItemInterop).GUID;
            hr = RoGetActivationFactory(hstr, ref interopIid, out var factoryObj);
            return hr == 0 ? factoryObj as IGraphicsCaptureItemInterop : null;
        }
        finally
        {
            WindowsDeleteString(hstr);
        }
    }

    private static async Task<SKBitmap?> CaptureItemSingleFrameAsync(GraphicsCaptureItem item, bool includeCursor, CancellationToken ct)
    {
        var size = item.Size;
        if (size.Width <= 0 || size.Height <= 0) return null;

        IntPtr d3dDevice = IntPtr.Zero;
        IntPtr d3dContext = IntPtr.Zero;
        IntPtr dxgiDevice = IntPtr.Zero;
        IntPtr winrtDevicePtr = IntPtr.Zero;

        try
        {
            const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
            var hr = D3D11CreateDevice(
                IntPtr.Zero, 1 /* HARDWARE */, IntPtr.Zero, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                IntPtr.Zero, 0, 7 /* SDK_VERSION */,
                out d3dDevice, out _, out d3dContext);
            if (hr != 0 || d3dDevice == IntPtr.Zero) return null;

            var dxgiIid = IID_IDXGIDevice;
            hr = Marshal.QueryInterface(d3dDevice, in dxgiIid, out dxgiDevice);
            if (hr != 0 || dxgiDevice == IntPtr.Zero) return null;

            hr = CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, out winrtDevicePtr);
            if (hr != 0 || winrtDevicePtr == IntPtr.Zero) return null;

            var direct3DDevice = WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(winrtDevicePtr);
            using var framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                direct3DDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, size);
            using var session = framePool.CreateCaptureSession(item);
            try { session.IsCursorCaptureEnabled = includeCursor; } catch { }

            var tcs = new TaskCompletionSource<SKBitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var reg = ct.Register(() => tcs.TrySetResult(null));

            framePool.FrameArrived += (sender, _) =>
            {
                try
                {
                    using var frame = sender.TryGetNextFrame();
                    if (frame is null) return;
                    var bmp = CopySurfaceToBitmap(d3dDevice, d3dContext, frame.Surface, frame.ContentSize.Width, frame.ContentSize.Height);
                    tcs.TrySetResult(bmp);
                }
                catch
                {
                    tcs.TrySetResult(null);
                }
            };

            session.StartCapture();
            return await tcs.Task;
        }
        finally
        {
            if (winrtDevicePtr != IntPtr.Zero) Marshal.Release(winrtDevicePtr);
            if (dxgiDevice != IntPtr.Zero) Marshal.Release(dxgiDevice);
            if (d3dContext != IntPtr.Zero) Marshal.Release(d3dContext);
            if (d3dDevice != IntPtr.Zero) Marshal.Release(d3dDevice);
        }
    }

    private static unsafe SKBitmap? CopySurfaceToBitmap(IntPtr d3dDevice, IntPtr d3dContext, IDirect3DSurface surface, int width, int height)
    {
        if (width <= 0 || height <= 0) return null;
        var surfAbi = WinRT.MarshalInterface<IDirect3DSurface>.FromManaged(surface);
        if (surfAbi == IntPtr.Zero) return null;
        IntPtr accessPtr = IntPtr.Zero;
        IntPtr srcTex = IntPtr.Zero;
        IntPtr stagingTex = IntPtr.Zero;
        try
        {
            var accessIid = IID_IDirect3DDxgiInterfaceAccess;
            if (Marshal.QueryInterface(surfAbi, in accessIid, out accessPtr) != 0) return null;

            var tex2dIid = new Guid("6F15AAF2-D208-4E89-9AB4-489535D34F9C"); // ID3D11Texture2D
            // IDirect3DDxgiInterfaceAccess::GetInterface is vtable slot 3
            var vtblAccess = *(IntPtr**)accessPtr;
            var getInterface = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)vtblAccess[3];
            if (getInterface(accessPtr, &tex2dIid, &srcTex) != 0 || srcTex == IntPtr.Zero) return null;

            var desc = new D3D11_TEXTURE2D_DESC
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = 1,
                ArraySize = 1,
                Format = 87, // DXGI_FORMAT_B8G8R8A8_UNORM
                SampleCount = 1,
                SampleQuality = 0,
                Usage = 3, // D3D11_USAGE_STAGING
                BindFlags = 0,
                CPUAccessFlags = 0x20000, // D3D11_CPU_ACCESS_READ
                MiscFlags = 0
            };

            // ID3D11Device::CreateTexture2D is vtable slot 5
            var vtblDev = *(IntPtr**)d3dDevice;
            var createTex = (delegate* unmanaged[Stdcall]<IntPtr, D3D11_TEXTURE2D_DESC*, IntPtr, IntPtr*, int>)vtblDev[5];
            if (createTex(d3dDevice, &desc, IntPtr.Zero, &stagingTex) != 0 || stagingTex == IntPtr.Zero) return null;

            // ID3D11DeviceContext::CopyResource is vtable slot 47
            var vtblCtx = *(IntPtr**)d3dContext;
            var copyRes = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)vtblCtx[47];
            copyRes(d3dContext, stagingTex, srcTex);

            // ID3D11DeviceContext::Map is vtable slot 14, Unmap is slot 15
            var map = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, D3D11_MAPPED_SUBRESOURCE*, int>)vtblCtx[14];
            var unmap = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)vtblCtx[15];

            D3D11_MAPPED_SUBRESOURCE mapped;
            if (map(d3dContext, stagingTex, 0, 1 /* D3D11_MAP_READ */, 0, &mapped) != 0) return null;
            try
            {
                var bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
                var dstBase = (byte*)bmp.GetPixels();
                int dstStride = bmp.RowBytes;
                var srcBase = (byte*)mapped.pData;
                int copyLen = Math.Min(dstStride, (int)mapped.RowPitch);
                for (int y = 0; y < height; y++)
                {
                    Buffer.MemoryCopy(srcBase + y * mapped.RowPitch, dstBase + y * dstStride, dstStride, copyLen);
                }
                return bmp;
            }
            finally
            {
                unmap(d3dContext, stagingTex, 0);
            }
        }
        finally
        {
            if (stagingTex != IntPtr.Zero) Marshal.Release(stagingTex);
            if (srcTex != IntPtr.Zero) Marshal.Release(srcTex);
            if (accessPtr != IntPtr.Zero) Marshal.Release(accessPtr);
            Marshal.Release(surfAbi);
        }
    }

    [ComImport]
    [Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        [PreserveSig] int CreateForWindow(IntPtr window, ref Guid iid, out IntPtr result);
        [PreserveSig] int CreateForMonitor(IntPtr monitor, ref Guid iid, out IntPtr result);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_TEXTURE2D_DESC
    {
        public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CPUAccessFlags, MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_MAPPED_SUBRESOURCE
    {
        public IntPtr pData;
        public uint RowPitch;
        public uint DepthPitch;
    }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(
        IntPtr pAdapter, int driverType, IntPtr software, uint flags,
        IntPtr pFeatureLevels, uint featureLevels, uint sdkVersion,
        out IntPtr ppDevice, out int pFeatureLevel, out IntPtr ppImmediateContext);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string sourceString, uint length, out IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object factory);
}
