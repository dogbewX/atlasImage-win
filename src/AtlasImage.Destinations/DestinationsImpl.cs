using System.Diagnostics;
using System.Runtime.InteropServices;
using AtlasImage.Core;
using SkiaSharp;

namespace AtlasImage.Destinations;

public sealed class EditorDestination(IEditorLauncher editor) : IDestination
{
    public DestinationId Id => DestinationId.Editor;
    public string Title => "Edit";
    public string Glyph => "✎";
    public char? KeyEquivalent => 'e';

    public Task<DestinationResult> PerformAsync(ExportedImage export, CancellationToken ct = default)
    {
        editor.Open(export.Image.Copy(), export.Scale, sourcePath: null);
        return Task.FromResult(DestinationResult.Done());
    }
}

public sealed class ClipboardDestination : IDestination
{
    public DestinationId Id => DestinationId.Clipboard;
    public string Title => "Copy";
    public string Glyph => "📋";
    public char? KeyEquivalent => 'c';

    public Task<DestinationResult> PerformAsync(ExportedImage export, CancellationToken ct = default)
    {
        Win32Clipboard.SetImage(export.Image, export.Scale);
        return Task.FromResult(DestinationResult.Done("Copied to clipboard"));
    }
}

public sealed class FileDestination(AppSettings settings) : IDestination
{
    private bool _warnedFallback;

    public DestinationId Id => DestinationId.File;
    public string Title => "Save";
    public string Glyph => "💾";
    public char? KeyEquivalent => 's';

    public Task<DestinationResult> PerformAsync(ExportedImage export, CancellationToken ct = default)
    {
        var encoded = ImageEncoder.Encode(export);
        var ext = ImageEncoder.GetExtension(encoded.Format);
        var folder = ResolveFolder(out var fallbackNote);
        var path = UniquePath(folder, export.SuggestedFilename, ext);

        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, encoded.Data);
        File.Move(tmp, path, overwrite: false);

        var msg = $"Saved to {Path.GetFileName(path)}";
        if (!string.IsNullOrEmpty(encoded.Note)) msg += $" ({encoded.Note})";
        if (!string.IsNullOrEmpty(fallbackNote)) msg += $" ({fallbackNote})";
        return Task.FromResult(DestinationResult.Done(msg, path));
    }

    public static string UniquePath(string folder, string baseName, string ext)
    {
        var candidate = Path.Combine(folder, $"{baseName}.{ext}");
        if (!File.Exists(candidate)) return candidate;
        for (int n = 2; n < 10_000; n++)
        {
            candidate = Path.Combine(folder, $"{baseName} {n}.{ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return Path.Combine(folder, $"{baseName} {Guid.NewGuid():N}.{ext}");
    }

    private string ResolveFolder(out string? fallbackNote)
    {
        fallbackNote = null;
        var preferred = settings.EffectiveSaveFolder;
        try
        {
            Directory.CreateDirectory(preferred);
            return preferred;
        }
        catch
        {
            var def = AppSettings.DefaultSaveFolder;
            Directory.CreateDirectory(def);
            if (!_warnedFallback)
            {
                _warnedFallback = true;
                fallbackNote = $"Save folder unavailable; saved to {def}";
            }
            return def;
        }
    }
}

public sealed class MailDestination : IDestination
{
    public DestinationId Id => DestinationId.Mail;
    public string Title => "Mail";
    public string Glyph => "✉";
    public char? KeyEquivalent => 'm';

    public Task<DestinationResult> PerformAsync(ExportedImage export, CancellationToken ct = default)
    {
        var tempPath = ImageEncoder.WriteTemporaryFile(export);
        var fileName = Path.GetFileName(tempPath);

        if (TrySendMapi(tempPath, fileName, export.SuggestedFilename))
            return Task.FromResult(DestinationResult.Done("Opened in mail app"));

        // Fallback to default mailto handler
        try
        {
            var uri = $"mailto:?subject={Uri.EscapeDataString(export.SuggestedFilename)}";
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return Task.FromResult(DestinationResult.Done("Opened mail client", tempPath));
        }
        catch
        {
            throw new InvalidOperationException("No default mail app is configured in Windows Settings › Apps › Default apps.");
        }
    }

    private static bool TrySendMapi(string filePath, string fileName, string subject)
    {
        try
        {
            var fileDesc = new MapiFileDescW
            {
                nPosition = -1,
                lpszPathName = filePath,
                lpszFileName = fileName
            };
            var filePtr = Marshal.AllocHGlobal(Marshal.SizeOf<MapiFileDescW>());
            try
            {
                Marshal.StructureToPtr(fileDesc, filePtr, false);
                var msg = new MapiMessageW
                {
                    lpszSubject = subject,
                    lpszNoteText = string.Empty,
                    nFileCount = 1,
                    lpFiles = filePtr
                };
                const uint MAPI_LOGON_UI = 0x00000001;
                const uint MAPI_DIALOG = 0x00000008;
                var rc = MAPISendMailW(IntPtr.Zero, IntPtr.Zero, ref msg, MAPI_LOGON_UI | MAPI_DIALOG, 0);
                // 0 = SUCCESS_SUCCESS, 1 = MAPI_USER_ABORT
                return rc == 0 || rc == 1;
            }
            finally
            {
                Marshal.DestroyStructure<MapiFileDescW>(filePtr);
                Marshal.FreeHGlobal(filePtr);
            }
        }
        catch
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MapiFileDescW
    {
        public uint ulReserved;
        public uint flFlags;
        public int nPosition;
        public string lpszPathName;
        public string lpszFileName;
        public IntPtr lpFileType;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MapiMessageW
    {
        public uint ulReserved;
        public string lpszSubject;
        public string lpszNoteText;
        public string? lpszMessageType;
        public string? lpszDateReceived;
        public string? lpszConversationID;
        public uint flFlags;
        public IntPtr lpOriginator;
        public uint nRecipCount;
        public IntPtr lpRecips;
        public uint nFileCount;
        public IntPtr lpFiles;
    }

    [DllImport("mapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint MAPISendMailW(IntPtr lhSession, IntPtr ulUIParam, ref MapiMessageW lpMessage, uint flFlags, uint ulReserved);
}

public sealed class ShareDestination : IDestination
{
    public DestinationId Id => DestinationId.Share;
    public string Title => "Share…";
    public string Glyph => "↗";
    public char? KeyEquivalent => null;

    public async Task<DestinationResult> PerformAsync(ExportedImage export, CancellationToken ct = default)
    {
        var tempPath = ImageEncoder.WriteTemporaryFile(export);
        if (await TryShowWindowsShareSheetAsync(tempPath, export.SuggestedFilename))
            return DestinationResult.Done("Opened Share sheet", tempPath);

        // Graceful fallback if WinRT Share UI cannot be invoked on current window context
        Win32Clipboard.SetImage(export.Image, export.Scale);
        WinNotifier.RevealInExplorer(tempPath);
        return DestinationResult.Done("Ready to share", tempPath);
    }

    private static async Task<bool> TryShowWindowsShareSheetAsync(string filePath, string title)
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;

            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(filePath);
            var interop = WinRT.CastExtensions.As<IDataTransferManagerInterop>(
                Windows.ApplicationModel.DataTransfer.DataTransferManager.As<IUnknownPlaceholder>());
            var iid = new Guid("A5CAEE9B-8708-49D1-8D36-67D25A8DA00C"); // IDataTransferManager
            var ptr = interop.GetForWindow(hwnd, ref iid);
            if (ptr == IntPtr.Zero) return false;

            var dtm = WinRT.MarshalInterface<Windows.ApplicationModel.DataTransfer.DataTransferManager>.FromAbi(ptr);
            Marshal.Release(ptr);

            void Handler(Windows.ApplicationModel.DataTransfer.DataTransferManager sender, Windows.ApplicationModel.DataTransfer.DataRequestedEventArgs args)
            {
                sender.DataRequested -= Handler;
                var data = args.Request.Data;
                data.Properties.Title = title;
                data.SetStorageItems([file]);
                data.SetBitmap(Windows.Storage.Streams.RandomAccessStreamReference.CreateFromFile(file));
            }

            dtm.DataRequested += Handler;
            interop.ShowShareUIForWindow(hwnd);
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Share", $"Native Windows Share Sheet unavailable, using fallback: {ex.Message}");
            return false;
        }
    }

    [ComImport]
    [Guid("00000000-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUnknownPlaceholder { }

    [ComImport]
    [Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDataTransferManagerInterop
    {
        IntPtr GetForWindow([In] IntPtr appWindow, [In] ref Guid riid);
        void ShowShareUIForWindow([In] IntPtr appWindow);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
}

public sealed class PrintDestination : IDestination
{
    public DestinationId Id => DestinationId.Print;
    public string Title => "Print…";
    public string Glyph => "🖨";
    public char? KeyEquivalent => 'p';

    public Task<DestinationResult> PerformAsync(ExportedImage export, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var printed = PrintFittedOnOnePage(export.Image, export.SuggestedFilename);
            return printed ? DestinationResult.Done("Sent to printer") : DestinationResult.Cancel();
        }, ct);
    }

    private static unsafe bool PrintFittedOnOnePage(SKBitmap bitmap, string docName)
    {
        var pd = new PRINTDLGW
        {
            lStructSize = Marshal.SizeOf<PRINTDLGW>(),
            Flags = 0x00000100 | 0x00000008 // PD_RETURNDC | PD_NOSELECTION
        };
        if (!PrintDlgW(ref pd)) return false;
        if (pd.hDC == IntPtr.Zero) return false;

        try
        {
            var di = new DOCINFOW
            {
                cbSize = Marshal.SizeOf<DOCINFOW>(),
                lpszDocName = docName
            };
            if (StartDocW(pd.hDC, ref di) <= 0) return false;
            try
            {
                if (StartPage(pd.hDC) <= 0) return false;

                int pageW = GetDeviceCaps(pd.hDC, 8);  // HORZRES
                int pageH = GetDeviceCaps(pd.hDC, 10); // VERTRES
                using var opaque = ImageEncoder.FlattenOnWhite(bitmap);

                double scale = Math.Min((double)pageW / opaque.Width, (double)pageH / opaque.Height);
                int drawW = Math.Max(1, (int)Math.Round(opaque.Width * scale));
                int drawH = Math.Max(1, (int)Math.Round(opaque.Height * scale));
                int drawX = (pageW - drawW) / 2;
                int drawY = (pageH - drawH) / 2;

                var bmi = new BITMAPINFO
                {
                    bmiHeader = new BITMAPINFOHEADER
                    {
                        biSize = (uint)sizeof(BITMAPINFOHEADER),
                        biWidth = opaque.Width,
                        biHeight = -opaque.Height,
                        biPlanes = 1,
                        biBitCount = 32,
                        biCompression = 0
                    }
                };

                StretchDIBits(pd.hDC, drawX, drawY, drawW, drawH, 0, 0, opaque.Width, opaque.Height,
                    (void*)opaque.GetPixels(), ref bmi, 0, 0x00CC0020);

                EndPage(pd.hDC);
                return true;
            }
            finally
            {
                EndDoc(pd.hDC);
            }
        }
        finally
        {
            DeleteDC(pd.hDC);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PRINTDLGW
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hDevMode;
        public IntPtr hDevNames;
        public IntPtr hDC;
        public uint Flags;
        public ushort nFromPage, nToPage, nMinPage, nMaxPage, nCopies;
        public IntPtr hInstance, lCustData, lpfnPrintHook, lpfnSetupHook, lpPrintTemplateName, lpSetupTemplateName, hPrintTemplate, hSetupTemplate;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DOCINFOW
    {
        public int cbSize;
        public string lpszDocName;
        public string? lpszOutput;
        public string? lpszDatatype;
        public uint fwType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth, biHeight;
        public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage;
        public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)] private static extern bool PrintDlgW(ref PRINTDLGW lppd);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern int StartDocW(IntPtr hdc, ref DOCINFOW lpdi);
    [DllImport("gdi32.dll")] private static extern int EndDoc(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern int StartPage(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern int EndPage(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern int GetDeviceCaps(IntPtr hdc, int index);
    [DllImport("gdi32.dll")] private static extern unsafe int StretchDIBits(IntPtr hdc, int xDest, int yDest, int destW, int destH, int xSrc, int ySrc, int srcW, int srcH, void* lpBits, ref BITMAPINFO lpbmi, uint iUsage, uint rop);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
}

public sealed class WinNotifier(AppSettings settings) : INotifier
{
    public event Action<string, string, string?>? ToastRequested;

    public void Notify(string title, string body, string? revealFilePath = null)
    {
        if (!settings.ShowNotification) return;
        ToastRequested?.Invoke(title, body, revealFilePath);
    }

    public void PlayCaptureSound()
    {
        if (!settings.PlaySound) return;
        try { MessageBeep(0x00000040u); } catch { }
    }

    public void PlayTickSound()
    {
        if (!settings.PlaySound) return;
        try { MessageBeep(0x00000000u); } catch { }
    }

    public static void RevealInExplorer(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        try
        {
            if (Directory.Exists(filePath))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{filePath}\"") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"") { UseShellExecute = true });
        }
        catch { }
    }

    [DllImport("user32.dll")] private static extern bool MessageBeep(uint uType);
}
